using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static ImmutableArray<IOperation> AggregateTaskValues(IOperation? argument, CancellationToken cancellationToken)
    {
        var values = KnownAggregateTaskValues(argument, cancellationToken);
        return values.IsDefault ? [] : values;
    }

    private static ImmutableArray<IOperation> KnownAggregateTaskValues(IOperation? argument, CancellationToken cancellationToken) => argument switch
    {
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
        IArrayCreationOperation array when array.DimensionSizes.Any(size => size.ConstantValue.Value is 0) => [],
        ICollectionExpressionOperation collection => [.. collection.Elements.SelectMany(element => ExpandTaskSpread(element, cancellationToken))],
        IConversionOperation { OperatorMethod: null } conversion => KnownAggregateTaskValues(conversion.Operand, cancellationToken),
        ILocalReferenceOperation { Local.Type: IArrayTypeSymbol } local => KnownAggregateTaskValues(StableTaskCollection(local, cancellationToken), cancellationToken),
        _ => default
    };

    private static IEnumerable<IOperation> ExpandTaskSpread(IOperation element, CancellationToken cancellationToken)
    {
        if (element is not ISpreadOperation spread)
        {
            return [element];
        }

        if (spread.ElementConversion.MethodSymbol is not null)
        {
            return [spread];
        }

        var values = KnownAggregateTaskValues(spread.Operand, cancellationToken);
        return values.IsDefault ? [spread] : values;
    }

    private static IOperation? StableTaskCollection(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration || declaration.Variable.Initializer is not { Value: var initializer })
        {
            return null;
        }

        var references = declaration.Block.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(identifier => identifier.Identifier.ValueText == local.Local.Name)
            .Select(identifier => declaration.Model.GetOperation(identifier, cancellationToken)).OfType<ILocalReferenceOperation>()
            .Where(reference => HttpSymbols.Same(reference.Local, local.Local));

        return references.All(reference => IsTaskJoinArgument(reference, declaration.Model.Compilation))
            ? declaration.Model.GetOperation(initializer, cancellationToken) : null;
    }

    private static bool IsTaskJoinArgument(ILocalReferenceOperation reference, Compilation compilation)
    {
        var parent = reference.Parent;
        while (parent is IConversionOperation { OperatorMethod: null } or ISpreadOperation or ICollectionExpressionOperation)
        {
            parent = parent.Parent;
        }

        return parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation call } && IsTaskAggregate(call, compilation);
    }
}
