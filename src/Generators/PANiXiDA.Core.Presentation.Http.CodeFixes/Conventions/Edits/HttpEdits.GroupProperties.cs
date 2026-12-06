using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private static async Task<Solution?> GetOnlyAsync(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        if (node.FirstAncestorOrSelf<PropertyDeclarationSyntax>() is not { AccessorList: { } accessors } property
            || model.GetDeclaredSymbol(property, cancellationToken) is not IPropertySymbol symbol
            || symbol.GetMethod?.DeclaredAccessibility != Accessibility.Public || symbol.SetMethod?.DeclaredAccessibility != Accessibility.Private
            || symbol.IsVirtual || symbol.IsOverride || symbol.IsRequired
            || accessors.Accessors.FirstOrDefault(accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration)
                || accessor.IsKind(SyntaxKind.InitAccessorDeclaration)) is not { Body: null, ExpressionBody: null } setter
            || HasSignificantTrivia(setter))
        {
            return null;
        }

        var references = await SymbolFinder.FindReferencesAsync(symbol, document.Project.Solution, cancellationToken).ConfigureAwait(false);
        foreach (var reference in references.SelectMany(group => group.Locations))
        {
            var root = await reference.Document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var syntax = root?.FindNode(reference.Location.SourceSpan, getInnermostNodeForTie: true);
            if (syntax is null || syntax.Ancestors().Any(parent => parent is AssignmentExpressionSyntax assignment
                    && assignment.Left.Span.Contains(syntax.Span) || parent is PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax))
            {
                return null;
            }
        }

        return Replace(document, property, property.WithAccessorList(accessors.WithAccessors(accessors.Accessors.Remove(setter))), cancellationToken);
    }
}
