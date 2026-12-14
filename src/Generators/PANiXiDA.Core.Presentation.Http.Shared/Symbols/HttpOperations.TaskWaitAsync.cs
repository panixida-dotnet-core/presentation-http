using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string WaitAsyncMethod = "WaitAsync";

    internal static (IOperation? Task, ImmutableArray<FaultType> Faults)? ObservedAsyncWait(IInvocationOperation call, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        if (call.TargetMethod.Name != WaitAsyncMethod || !IsFrameworkAwaitable(call.TargetMethod.ContainingType, compilation))
        {
            return null;
        }

        var task = call.Instance!;
        var state = WaitedTaskState(task, compilation, resolve);
        if (state is WaitTaskState.Completed or WaitTaskState.Canceled)
        {
            return (task, []);
        }

        var cancellation = WaitCancellation(call, compilation, resolve);
        var timeout = WaitTimeout(call, compilation, resolve);
        return (state == WaitTaskState.Pending ? null : task, AsyncWaitFaults(compilation, cancellation, timeout));
    }

    private static ImmutableArray<FaultType> AsyncWaitFaults(Compilation compilation, bool? cancellation, int? timeout)
    {
        var faults = ImmutableArray.CreateBuilder<FaultType>(2);
        if (cancellation is not false)
        {
            faults.Add(new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.TaskCanceledException), isExact: true));
        }

        if (cancellation is not true && timeout != Timeout.Infinite)
        {
            faults.Add(new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.TimeoutException), isExact: true));
        }

        return faults.ToImmutable();
    }
}
