using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    internal static async Task<Solution?> ApplyAsync(Document document, SyntaxNode node, Diagnostic diagnostic, CancellationToken cancellationToken)
    {
        if (diagnostic.Properties.ContainsKey(HttpDiagnosticProperties.GeneratedDeclaration)
            || await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false) is not { } model)
        {
            return null;
        }

        diagnostic.Properties.TryGetValue(HttpDiagnosticProperties.Target, out var target);
        return diagnostic.Id switch
        {
            HttpDiagnosticIds.DuplicateAuthorization when diagnostic.Properties.ContainsKey(HttpDiagnosticProperties.Fix) =>
                RemoveAuthorization(document, model, node, cancellationToken),
            HttpDiagnosticIds.CreatedRoute => UseRouteName(document, model, node, cancellationToken),
            HttpDiagnosticIds.MediatorMapping => InlineMapper(document, model, node, cancellationToken),
            HttpDiagnosticIds.GroupProperty => await GetOnlyAsync(document, model, node, cancellationToken).ConfigureAwait(false),
            _ => await EditTypeAsync(document, model, node, diagnostic.Id, target, cancellationToken).ConfigureAwait(false)
        };
    }

    private static Solution Replace(Document document, SyntaxNode original, SyntaxNode replacement, CancellationToken cancellationToken)
    {
        var root = original.SyntaxTree.GetRoot(cancellationToken);
        var updated = replacement.WithTriviaFrom(original).WithAdditionalAnnotations(Formatter.Annotation);
        return document.WithSyntaxRoot(root.ReplaceNode(original, updated)).Project.Solution;
    }

    private static Solution? EditIfBound(SemanticModel model, int position, ExpressionSyntax expression, ISymbol? expected,
        Func<Solution> edit)
    {
        var symbol = model.GetSpeculativeSymbolInfo(position, expression, SpeculativeBindingOption.BindAsExpression).Symbol;
        return HttpSymbols.Same(symbol, expected) ? edit() : null;
    }

    private static bool HasSignificantTrivia(SyntaxNode node)
    {
        return node.DescendantTrivia().Any(trivia => !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia));
    }

    private static bool IsInternal(INamedTypeSymbol type, Solution solution)
    {
        return type.ContainingType is null && type.DeclaredAccessibility == Accessibility.Internal && !type.IsFileLocal
            && type.ContainingAssembly.GetAttributes().Where(attribute =>
                attribute.AttributeClass!.ToDisplayString() == HttpMetadataNames.InternalsVisibleToAttribute)
            .All(attribute => attribute.ConstructorArguments.FirstOrDefault().Value is string name
                && solution.Projects.Any(project => string.Equals(project.AssemblyName, name.Split(',')[0], StringComparison.OrdinalIgnoreCase)));
    }
}
