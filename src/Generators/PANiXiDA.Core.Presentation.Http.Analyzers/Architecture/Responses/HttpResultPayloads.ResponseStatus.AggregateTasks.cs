using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private readonly INamedTypeSymbol? taskType = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.Task);

    private bool IsTaskWhenAll(IInvocationOperation call) => call.TargetMethod.Name == nameof(Task.WhenAll)
        && HttpOperations.IsDeclaredBy(call, taskType);

    private bool AggregateTasksWriteResponseStatus(ResponseInvocation invocation, List<ResponseScope> inspected)
    {
        var members = AggregateTaskMembers(invocation.Call);
        var calls = members.OfType<IInvocationOperation>().Select(invocation.AggregateTask).ToArray();
        if (invocation.MatchesAnyTarget)
        {
            return calls.Any(member => InvocationWritesResponseStatus(member, inspected));
        }

        return members.All(IsKnownAggregateTask) && AggregateTasksLeaveNonOk(calls, inspected);
    }

    private IOperation?[] AggregateTaskMembers(IInvocationOperation aggregate)
    {
        var argument = HttpSymbols.SingleOrDefaultIfUnique(aggregate.Arguments)?.Value;
        return [.. AggregateTaskValues(argument).Select(value => HttpOperations.AwaitedValue(value, symbols.Compilation, cancellationToken))];
    }

    private static ImmutableArray<IOperation> AggregateTaskValues(IOperation? argument) => argument switch
    {
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
        ICollectionExpressionOperation collection => collection.Elements,
        IConversionOperation { OperatorMethod: null } conversion => AggregateTaskValues(conversion.Operand),
        _ => []
    };

    private IOperation?[] AwaitedAggregateMembers(IAwaitOperation awaited) =>
        HttpOperations.AwaitedValue(awaited.Operation, symbols.Compilation, cancellationToken) is IInvocationOperation aggregate && IsTaskWhenAll(aggregate)
            ? AggregateTaskMembers(aggregate) : [];

    private bool AggregateTasksLeaveNonOk(ResponseInvocation[] calls, List<ResponseScope> inspected)
    {
        var nonOk = false;
        foreach (var member in calls)
        {
            if (InvocationWritesResponseStatus(member, inspected))
            {
                nonOk = true;
            }
            else if (InvocationWritesResponseStatus(new ResponseInvocation(member.Call, member.Scope, matchesAnyTarget: true), inspected))
            {
                return false;
            }
        }

        return nonOk;
    }

    private bool IsKnownAggregateTask(IOperation? operation) => operation is IInvocationOperation
        || operation is IPropertyReferenceOperation { Property.Name: nameof(Task.CompletedTask) } completed
            && HttpSymbols.Same(completed.Property.ContainingType, taskType);
}
