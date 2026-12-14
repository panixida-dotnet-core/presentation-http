using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static ImmutableArray<IOperation> AggregateTaskValues(IOperation? argument, CancellationToken cancellationToken) =>
        [.. AggregateTaskMembers(argument, false, null, null, null, cancellationToken).Select(value => value.Operation)];

    internal static ImmutableArray<(IOperation Operation, TScope Scope)> AggregateTaskValues<TScope>(IOperation? argument, TScope scope,
        Func<IOperation, TScope, IEnumerable<(IOperation Operation, TScope Scope)>> sourceValues, CancellationToken cancellationToken) =>
        AggregateTaskMembers(argument, scope, sourceValues, null, null, cancellationToken);

    internal static ImmutableArray<(IOperation Operation, TScope Scope, TaskObservation Observation)> ObservedAggregateTaskMembers<TScope>(IInvocationOperation call,
        Compilation compilation, TScope scope, Func<IOperation, TScope, IEnumerable<(IOperation Operation, TScope Scope)>> sourceValues,
        Func<IOperation, TScope, IOperation> resolve, TaskObservation observation, CancellationToken cancellationToken)
    {
        var finiteWait = call.TargetMethod.Name == nameof(Task.WaitAll)
            && WaitTimeout(call, compilation, operand => resolve(operand, scope)) != Timeout.Infinite;
        var origin = (Scope: scope, Observation: observation.WithResultDepth(0));
        return [.. AggregateTaskMembers(AggregateTaskArgument(call), origin, Sources, Resolve, finiteWait ? CanComplete : null, cancellationToken)
            .Select(member => (member.Operation, member.Scope.Scope, member.Scope.Observation))];

        IEnumerable<(IOperation Operation, (TScope Scope, TaskObservation Observation) Scope)> Sources(IOperation value,
            (TScope Scope, TaskObservation Observation) memberOrigin)
        {
            if (value is IFieldReferenceOperation field)
            {
                return ObservedTaskCollectionField(field, compilation, memberOrigin.Observation, cancellationToken) is { } contents
                    ? [(contents.Value, (memberOrigin.Scope, contents.Observation))] : [];
            }

            return sourceValues(value, memberOrigin.Scope).Select(source => (source.Operation, (source.Scope, memberOrigin.Observation)));
        }

        IOperation Resolve(IOperation operand, (TScope Scope, TaskObservation Observation) memberOrigin) => resolve(operand, memberOrigin.Scope);

        bool CanComplete(IOperation value, (TScope Scope, TaskObservation Observation) memberOrigin) =>
            WaitedTaskState(value, compilation, operand => Resolve(operand, memberOrigin)) != WaitTaskState.Pending;
    }

    private static ImmutableArray<(IOperation Operation, TScope Scope)> AggregateTaskMembers<TScope>(IOperation? argument, TScope scope,
        Func<IOperation, TScope, IEnumerable<(IOperation Operation, TScope Scope)>>? sourceValues, Func<IOperation, TScope, IOperation>? resolve,
        Func<IOperation, TScope, bool>? canComplete, CancellationToken cancellationToken)
    {
        var members = ReadTaskCollection(argument, scope, sourceValues, resolve, canComplete, cancellationToken);
        return members is { IsDefault: false } known ? known : [];
    }

    private static ImmutableArray<(IOperation Operation, TScope Scope)>? ReadTaskCollection<TScope>(IOperation? argument, TScope scope,
        Func<IOperation, TScope, IEnumerable<(IOperation Operation, TScope Scope)>>? sourceValues, Func<IOperation, TScope, IOperation>? resolve,
        Func<IOperation, TScope, bool>? canComplete, CancellationToken cancellationToken)
    {
        if (argument is not null && resolve is not null && TaskValueBranches(argument, value => resolve(value, scope)) is { } branches)
        {
            return MergeTaskCollectionBranches(branches.Select(branch =>
                ReadTaskCollection(branch, scope, sourceValues, resolve, canComplete, cancellationToken)));
        }

        return argument switch
        {
            IArrayCreationOperation { Initializer: { } initializer } =>
                ReadTaskCollectionElements(initializer.ElementValues, scope, sourceValues, resolve, canComplete, cancellationToken),
            IArrayCreationOperation array when array.DimensionSizes.Any(size => size.ConstantValue.Value is 0) => [],
            ICollectionExpressionOperation collection =>
                ReadTaskCollectionElements(collection.Elements, scope, sourceValues, resolve, canComplete, cancellationToken),
            IConversionOperation { OperatorMethod: null } conversion =>
                ReadTaskCollection(conversion.Operand, scope, sourceValues, resolve, canComplete, cancellationToken),
            ILocalReferenceOperation { Local.Type: IArrayTypeSymbol } local =>
                ReadTaskCollection(StableTaskCollection(local, cancellationToken), scope, sourceValues, resolve, canComplete, cancellationToken),
            IFieldReferenceOperation or IParameterReferenceOperation or IInvocationOperation or IPropertyReferenceOperation { Property.GetMethod: not null }
                when sourceValues is not null => ReadTaskCollectionSources(argument, scope, sourceValues, resolve, canComplete, cancellationToken),
            _ => default(ImmutableArray<(IOperation Operation, TScope Scope)>)
        };
    }

    private static ImmutableArray<(IOperation Operation, TScope Scope)>? ReadTaskCollectionSources<TScope>(IOperation operation, TScope scope,
        Func<IOperation, TScope, IEnumerable<(IOperation Operation, TScope Scope)>> sourceValues, Func<IOperation, TScope, IOperation>? resolve,
        Func<IOperation, TScope, bool>? canComplete, CancellationToken cancellationToken)
    {
        var values = sourceValues(operation, scope).Where(source => !SameSyntax(source.Operation, operation)).ToArray();
        if (values.Length == 0 || operation is IParameterReferenceOperation parameter && !IsStableTaskCollectionParameter(parameter, cancellationToken))
        {
            return default(ImmutableArray<(IOperation Operation, TScope Scope)>);
        }

        return MergeTaskCollectionBranches(values.Select(source =>
            ReadTaskCollection(source.Operation, source.Scope, sourceValues, resolve, canComplete, cancellationToken)));
    }

    private static ImmutableArray<(IOperation Operation, TScope Scope)>? ReadTaskCollectionElements<TScope>(ImmutableArray<IOperation> elements,
        TScope scope, Func<IOperation, TScope, IEnumerable<(IOperation Operation, TScope Scope)>>? sourceValues,
        Func<IOperation, TScope, IOperation>? resolve, Func<IOperation, TScope, bool>? canComplete, CancellationToken cancellationToken)
    {
        var members = ImmutableArray.CreateBuilder<(IOperation Operation, TScope Scope)>(elements.Length);
        foreach (var element in elements)
        {
            var additions = element is ISpreadOperation { ElementConversion.MethodSymbol: null } spread
                ? ReadTaskCollection(spread.Operand, scope, sourceValues, resolve, canComplete, cancellationToken)
                : ReadTaskMember(element, scope, canComplete);
            if (additions is not { } possible)
            {
                return null;
            }

            if (possible.IsDefault)
            {
                members.Add((element, scope));
            }
            else
            {
                members.AddRange(possible);
            }
        }

        return members.ToImmutable();
    }

    private static ImmutableArray<(IOperation Operation, TScope Scope)>? ReadTaskMember<TScope>(IOperation element, TScope scope,
        Func<IOperation, TScope, bool>? canComplete) => canComplete?.Invoke(element, scope) is false ? null : [(element, scope)];

    private static ImmutableArray<(IOperation Operation, TScope Scope)>? MergeTaskCollectionBranches<TScope>(
        IEnumerable<ImmutableArray<(IOperation Operation, TScope Scope)>?> alternatives)
    {
        var possible = alternatives.OfType<ImmutableArray<(IOperation Operation, TScope Scope)>>().ToArray();
        return possible.Length == 0 ? null : [.. possible.Where(members => !members.IsDefault).SelectMany(members => members)];
    }
}
