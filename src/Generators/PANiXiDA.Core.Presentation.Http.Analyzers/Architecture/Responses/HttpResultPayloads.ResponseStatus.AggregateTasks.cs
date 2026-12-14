using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private readonly INamedTypeSymbol? taskType = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.Task);

    private bool AggregateTasksWriteResponseStatus(ResponseInvocation invocation, List<ResponseScope> inspected)
    {
        var members = AggregateTaskMembers(invocation.Invocation, invocation.Scope);
        var calls = members.OfType<IInvocationOperation>().Select(invocation.AggregateTask).ToArray();
        if (invocation.MatchesAnyTarget)
        {
            return calls.Any(member => InvocationWritesResponseStatus(member, inspected));
        }

        return members.All(IsKnownAggregateTask) && AggregateTasksLeaveNonOk(calls, inspected);
    }

    private IOperation?[] AggregateTaskMembers(IInvocationOperation aggregate, ResponseScope scope)
    {
        var argument = HttpOperations.AggregateTaskArgument(aggregate);
        return [.. HttpOperations.AggregateTaskValues(argument, cancellationToken)
            .Select(value => HttpOperations.ResolveLocalValue(value, cancellationToken))
            .Select(value => UnwrapResponseTask(value, scope) as IInvocationOperation ?? value)];
    }

    private bool AggregateTasksLeaveNonOk(ResponseInvocation[] calls, List<ResponseScope> inspected)
    {
        var nonOk = false;
        foreach (var member in calls)
        {
            if (InvocationWritesResponseStatus(member, inspected))
            {
                nonOk = true;
            }
            else if (InvocationWritesResponseStatus(member.WithAnyTarget(), inspected)
                || InvocationWritesResponseStatus(new ResponseInvocation(member.Call, member.Scope, matchesAnyTarget: true), inspected))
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
