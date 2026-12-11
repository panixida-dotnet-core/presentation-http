using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private static async Task<Solution?> GetOnlyAsync(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        if (node.FirstAncestorOrSelf<PropertyDeclarationSyntax>() is not { AccessorList: { } accessors } property)
        {
            return null;
        }

        var symbol = model.GetDeclaredSymbol(property, cancellationToken)!;
        if (symbol.GetMethod?.DeclaredAccessibility != Accessibility.Public || symbol.SetMethod?.DeclaredAccessibility != Accessibility.Private
            || symbol.IsVirtual || symbol.IsOverride || symbol.IsRequired || symbol.IsPartialDefinition || symbol.PartialDefinitionPart is not null
            || accessors.Accessors.FirstOrDefault(accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration)
                || accessor.IsKind(SyntaxKind.InitAccessorDeclaration)) is not { Body: null, ExpressionBody: null } setter
            || HasSignificantTrivia(setter))
        {
            return null;
        }

        var references = await SymbolFinder.FindReferencesAsync(symbol, document.Project.Solution, cancellationToken).ConfigureAwait(false);
        foreach (var location in references.SelectMany(group => group.Locations).Select(reference => reference.Location))
        {
            var root = await location.SourceTree!.GetRootAsync(cancellationToken).ConfigureAwait(false);
            var syntax = root.FindNode(location.SourceSpan, getInnermostNodeForTie: true);
            if (syntax.Ancestors().Any(parent => parent is AssignmentExpressionSyntax assignment
                    && assignment.Left.Span.Contains(syntax.Span) || parent is PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax))
            {
                return null;
            }
        }

        return Replace(document, property, property.WithAccessorList(accessors.WithAccessors(accessors.Accessors.Remove(setter))), cancellationToken);
    }
}
