using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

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
                .Select(assignment => model.GetOperation(assignment, cancellationToken))
                .OfType<IAssignmentOperation>()
                .Any(assignment => WritesProperty(assignment.Target, property));
        });
    }

    private static bool WritesProperty(IOperation target, IPropertySymbol property) => target switch
    {
        IPropertyReferenceOperation reference => HttpSymbols.Same(reference.Property.OriginalDefinition, property.OriginalDefinition),
        ITupleOperation tuple => tuple.Elements.Any(element => WritesProperty(element, property)),
        _ => false
    };
}
