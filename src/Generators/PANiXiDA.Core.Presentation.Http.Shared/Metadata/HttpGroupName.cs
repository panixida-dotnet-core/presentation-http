using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Metadata;

internal static class HttpGroupName
{
    internal static bool MatchesFeature(Compilation compilation, IPropertySymbol? property, string feature, CancellationToken cancellationToken)
    {
        var implementation = property?.PartialImplementationPart ?? property;
        if (implementation?.DeclaringSyntaxReferences.FirstOrDefault() is not { } declaration
            || !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return false;
        }

        var expression = HttpMetadata.SourceExpression(implementation, cancellationToken)
            ?? ReadOnlyInitializer(compilation, implementation, declaration, cancellationToken);
        return expression is not null
            && compilation.GetSemanticModel(expression.SyntaxTree).GetConstantValue(expression, cancellationToken) is { Value: string value }
            && string.Equals(value, feature, StringComparison.Ordinal);
    }

    private static ExpressionSyntax? ReadOnlyInitializer(Compilation compilation, IPropertySymbol property, SyntaxReference declaration, CancellationToken cancellationToken)
    {
        if (property.SetMethod is not null
            || declaration.GetSyntax(cancellationToken) is not PropertyDeclarationSyntax
            {
                Initializer.Value: { } initializer,
                AccessorList.Accessors.Count: 1
            } syntax || syntax.AccessorList.Accessors[0] is not
            { RawKind: (int)SyntaxKind.GetAccessorDeclaration, Body: null, ExpressionBody: null })
        {
            return null;
        }

        return property.ContainingType.InstanceConstructors.All(constructor => !ConstructorAssignsProperty(compilation, constructor, property, cancellationToken))
            ? initializer : null;
    }

    private static bool ConstructorAssignsProperty(Compilation compilation, IMethodSymbol constructor, IPropertySymbol property, CancellationToken cancellationToken)
    {
        return constructor.DeclaringSyntaxReferences.Any(reference =>
        {
            var model = compilation.GetSemanticModel(reference.SyntaxTree);
            return reference.GetSyntax(cancellationToken).DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .SelectMany(assignment => assignment.Left.DescendantNodesAndSelf().OfType<SimpleNameSyntax>())
                .Any(name => name.Identifier.ValueText == property.Name
                    && HttpSymbols.Same(model.GetSymbolInfo(name, cancellationToken).Symbol?.OriginalDefinition, (property.PartialDefinitionPart ?? property).OriginalDefinition));
        });
    }
}
