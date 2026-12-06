using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Rename;
using Microsoft.CodeAnalysis.Simplification;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private const string TemporaryFolder = "Temporary";

    private static async Task<Solution?> MatchNamespaceAsync(Document document, TypeDeclarationSyntax declaration,
        INamedTypeSymbol type, string? target, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(target) || target == type.ContainingNamespace.ToDisplayString()
            || target!.Split(HttpMetadataNames.NamespaceSeparatorChar).Any(segment => !SyntaxFacts.IsValidIdentifier(segment))
            || type.DeclaringSyntaxReferences.Count(part => !part.SyntaxTree.FilePath.EndsWith(HttpConventions.GeneratedFileSuffix, StringComparison.OrdinalIgnoreCase)) != 1
            || declaration.Parent is not BaseNamespaceDeclarationSyntax { Members.Count: 1, Parent: CompilationUnitSyntax { Members.Count: 1 } })
        {
            return null;
        }

        var (solution, tracked) = await TrackNamespaceReferencesAsync(document.Project.Solution, type, cancellationToken).ConfigureAwait(false);
        var project = document.Project;
        var folders = document.Folders;
        var temporary = solution.WithProjectDefaultNamespace(project.Id, target)
            .WithDocumentFolders(document.Id, [TemporaryFolder]).GetDocument(document.Id)!;
        var actions = await Renamer.RenameDocumentAsync(temporary, default, newDocumentName: null, newDocumentFolders: [],
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (actions.ApplicableActions.IsEmpty)
        {
            return null;
        }

        var moved = await actions.UpdateSolutionAsync(temporary.Project.Solution, cancellationToken).ConfigureAwait(false);
        moved = moved.WithProjectDefaultNamespace(project.Id, project.DefaultNamespace).WithDocumentFolders(document.Id, folders);
        var movedDocument = moved.GetDocument(document.Id)!;
        var movedRoot = await movedDocument.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var movedModel = await movedDocument.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (movedRoot?.DescendantNodes().OfType<TypeDeclarationSyntax>().FirstOrDefault() is not { } movedDeclaration
            || movedModel?.GetDeclaredSymbol(movedDeclaration, cancellationToken) is not INamedTypeSymbol movedType
            || movedType.ContainingNamespace.ToDisplayString() != target
            || movedType.DeclaringSyntaxReferences.Length != type.DeclaringSyntaxReferences.Length
            || movedType.ContainingNamespace.GetTypeMembers(type.Name, type.Arity).Length != 1)
        {
            return null;
        }

        moved = await RepairNamespaceReferencesAsync(moved, tracked, movedType, target, cancellationToken).ConfigureAwait(false);
        return await RemoveObsoleteUsingsAsync(moved, tracked.Keys.Append(document.Id).Distinct(),
            type.ContainingNamespace.ToDisplayString(), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(Solution Solution, Dictionary<DocumentId, SyntaxAnnotation> Tracked)> TrackNamespaceReferencesAsync(
        Solution solution, INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        var references = (await SymbolFinder.FindReferencesAsync(type, solution, cancellationToken).ConfigureAwait(false))
            .SelectMany(group => group.Locations).Where(reference => !reference.IsImplicit).GroupBy(reference => reference.Document.Id).ToArray();
        var tracked = new Dictionary<DocumentId, SyntaxAnnotation>();
        foreach (var group in references)
        {
            var referenceDocument = solution.GetDocument(group.Key);
            var root = referenceDocument is null ? null : await referenceDocument.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            if (root is null)
            {
                continue;
            }

            var names = group.Select(reference => root.FindToken(reference.Location.SourceSpan.Start, findInsideTrivia: true).Parent)
                .OfType<SimpleNameSyntax>().Distinct().ToArray();
            var annotation = new SyntaxAnnotation();
            tracked.Add(group.Key, annotation);
            solution = solution.WithDocumentSyntaxRoot(group.Key, root.ReplaceNodes(names, (_, updated) => updated.WithAdditionalAnnotations(annotation)));
        }

        return (solution, tracked);
    }

    private static async Task<Solution> RepairNamespaceReferencesAsync(Solution moved, Dictionary<DocumentId, SyntaxAnnotation> tracked,
        INamedTypeSymbol movedType, string target, CancellationToken cancellationToken)
    {
        foreach (var entry in tracked)
        {
            var referenceDocument = moved.GetDocument(entry.Key)!;
            var root = (await referenceDocument.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
            var model = (await referenceDocument.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
            var names = root.GetAnnotatedNodes(entry.Value).OfType<SimpleNameSyntax>()
                .Where(name => !RefersTo(model.GetSymbolInfo(name, cancellationToken).Symbol, movedType))
                .Select(QualifiedReference).Distinct().ToArray();
            moved = moved.WithDocumentSyntaxRoot(entry.Key, root.ReplaceNodes(names, (_, updated) =>
            {
                var replacement = updated switch
                {
                    QualifiedNameSyntax qualified => qualified.WithLeft(SyntaxFactory.ParseName(HttpMetadataNames.GlobalNamespacePrefix + target)),
                    MemberAccessExpressionSyntax access => (SyntaxNode)access.WithExpression(SyntaxFactory.ParseExpression(HttpMetadataNames.GlobalNamespacePrefix + target)),
                    SimpleNameSyntax simple => SyntaxFactory.QualifiedName(SyntaxFactory.ParseName(HttpMetadataNames.GlobalNamespacePrefix + target), simple.WithoutTrivia()),
                    _ => updated
                };
                return replacement.WithTriviaFrom(updated).WithAdditionalAnnotations(Formatter.Annotation, Simplifier.Annotation);
            }));
        }

        return moved;
    }

    private static async Task<Solution> RemoveObsoleteUsingsAsync(Solution moved, IEnumerable<DocumentId> documents,
        string previousNamespace, CancellationToken cancellationToken)
    {
        foreach (var id in documents)
        {
            var candidate = moved.GetDocument(id)!;
            var root = (await candidate.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
            var model = (await candidate.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
            var missing = root.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(directive =>
                directive.Alias is null && directive.StaticKeyword == default && directive.Name is { } name
                && (name.ToString() == previousNamespace || name.ToString() == HttpMetadataNames.GlobalNamespacePrefix + previousNamespace)
                && model.GetSymbolInfo(name, cancellationToken).Symbol is not INamespaceSymbol && !HasSignificantTrivia(directive));
            moved = moved.WithDocumentSyntaxRoot(id, root.RemoveNodes(missing, SyntaxRemoveOptions.KeepExteriorTrivia)!);
        }

        return moved;
    }

    private static SyntaxNode QualifiedReference(SimpleNameSyntax name)
    {
        return name.Parent switch
        {
            QualifiedNameSyntax qualified when qualified.Right == name => qualified,
            MemberAccessExpressionSyntax access when access.Name == name => access,
            _ => name
        };
    }

    private static bool RefersTo(ISymbol? symbol, INamedTypeSymbol target)
    {
        return symbol is INamedTypeSymbol type && type.ContainingAssembly.Identity.Equals(target.ContainingAssembly.Identity)
            && type.OriginalDefinition.ToDisplayString() == target.OriginalDefinition.ToDisplayString();
    }
}
