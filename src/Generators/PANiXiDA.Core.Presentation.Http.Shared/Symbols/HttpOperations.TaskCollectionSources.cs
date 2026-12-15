using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IOperation? StableTaskCollection(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration || declaration.Variable.Initializer is not { Value: var initializer })
        {
            return null;
        }

        return OnlyReadsTaskCollection(declaration.Scope, declaration.Model, local.Local, local, cancellationToken)
            ? declaration.Model.GetOperation(initializer, cancellationToken) : null;
    }

    private static bool IsStableTaskCollectionParameter(IParameterReferenceOperation reference, CancellationToken cancellationToken)
    {
        var model = reference.SemanticModel!;
        return OnlyReadsTaskCollection(model.SyntaxTree.GetRoot(cancellationToken), model, reference.Parameter, reference, cancellationToken);
    }

    private static (IOperation Value, TaskObservation Observation)? ObservedTaskCollectionField(IFieldReferenceOperation reference,
        Compilation compilation, TaskObservation observation, CancellationToken cancellationToken)
    {
        var field = reference.Field.OriginalDefinition;
        if (field is not { IsReadOnly: true, DeclaredAccessibility: Accessibility.Private, Type: IArrayTypeSymbol }
            || observation.FollowingField(reference.Field) is not { } fieldObservation)
        {
            return null;
        }

        var initializer = Unwrap(StableReadonlyFieldInitializer(field, compilation, cancellationToken));
        return initializer is IArrayCreationOperation or ICollectionExpressionOperation
            && OnlyAggregatesUseTaskCollectionField(field, compilation, cancellationToken) ? (initializer, fieldObservation) : null;
    }

    private static bool OnlyAggregatesUseTaskCollectionField(IFieldSymbol field, Compilation compilation, CancellationToken cancellationToken)
    {
        var enclosingType = field.ContainingType;
        while (enclosingType.ContainingType is { } containingType)
        {
            enclosingType = containingType;
        }

        return enclosingType.DeclaringSyntaxReferences.All(site => compilation.ContainsSyntaxTree(site.SyntaxTree)
            && OnlyReadsTaskCollection(site.GetSyntax(cancellationToken), compilation.GetSemanticModel(site.SyntaxTree), field, null, cancellationToken));
    }

    private static bool OnlyReadsTaskCollection(SyntaxNode declaration, SemanticModel model, ISymbol symbol, IOperation? consumed,
        CancellationToken cancellationToken) => CollectionUsesAreKnown(declaration, model, symbol,
        reference => SameSyntax(consumed, reference) || IsTaskJoinArgument(reference, model.Compilation), cancellationToken);

    private static bool IsTaskJoinArgument(IOperation reference, Compilation compilation)
    {
        var parent = reference.Parent;
        while (parent is IConversionOperation { OperatorMethod: null } or ISpreadOperation or ICollectionExpressionOperation)
        {
            parent = parent.Parent;
        }

        return parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation call } && IsTaskAggregate(call, compilation);
    }
}
