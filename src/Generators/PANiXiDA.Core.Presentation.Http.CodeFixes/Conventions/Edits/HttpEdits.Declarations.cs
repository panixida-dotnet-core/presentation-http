using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private static async Task<Solution?> EditTypeAsync(Document document, SemanticModel model, SyntaxNode node, string id,
        string? target, CancellationToken cancellationToken)
    {
        if (node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { } declaration
            || model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type || !IsInternal(type, document.Project.Solution))
        {
            return null;
        }

        switch (id)
        {
            case HttpDiagnosticIds.Sealed:
                if (type.IsSealed || type.IsAbstract || type.GetMembers().Any(member => !member.IsImplicitlyDeclared
                    && (member.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedOrInternal or Accessibility.ProtectedAndInternal
                        || !member.IsOverride && member.IsVirtual))
                    || (await SymbolFinder.FindDerivedClassesAsync(type, document.Project.Solution, cancellationToken: cancellationToken)
                        .ConfigureAwait(false)).Any())
                {
                    return null;
                }

                var index = declaration.Modifiers.IndexOf(SyntaxKind.PartialKeyword);
                return Replace(document, declaration, declaration.WithModifiers(declaration.Modifiers.Insert(
                    index < 0 ? declaration.Modifiers.Count : index, SyntaxFactory.Token(SyntaxKind.SealedKeyword))), cancellationToken);

            case HttpDiagnosticIds.GroupTypeName:
            case HttpDiagnosticIds.EndpointSuffix:
            case HttpDiagnosticIds.MapperSuffix:
                return await RenameTypeAsync(document.Project.Solution, model.Compilation, type, target, cancellationToken)
                    .ConfigureAwait(false);

            case HttpDiagnosticIds.GroupLayout:
            case HttpDiagnosticIds.EndpointLayout:
            case HttpDiagnosticIds.Colocation:
                if (string.IsNullOrEmpty(target)
                    || !await PreservesTypeMetadataAsync(document.Project.Solution, model.Compilation, type, cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                return await MatchNamespaceAsync(document, declaration, type, target, cancellationToken).ConfigureAwait(false);

            default:
                return null;
        }
    }
}
