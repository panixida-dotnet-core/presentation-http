using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Metadata;

internal static class HttpMetadataInitializer
{
    internal static bool IsUnchanged(Compilation compilation, INamedTypeSymbol type, IPropertySymbol property, CancellationToken cancellationToken) =>
        type.InstanceConstructors.All(constructor => !ConstructorAssignsProperty(compilation, constructor, property, cancellationToken));

    private static bool ConstructorAssignsProperty(Compilation compilation, IMethodSymbol constructor, IPropertySymbol property, CancellationToken cancellationToken)
    {
        return constructor.DeclaringSyntaxReferences.Any(reference =>
        {
            var model = compilation.GetSemanticModel(reference.SyntaxTree);
            return reference.GetSyntax(cancellationToken).DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .SelectMany(assignment => assignment.Left.DescendantNodesAndSelf().OfType<SimpleNameSyntax>())
                .Any(name => name.Identifier.ValueText == property.Name
                    && HttpSymbols.Same(model.GetSymbolInfo(name, cancellationToken).Symbol?.OriginalDefinition, property.OriginalDefinition));
        });
    }
}
