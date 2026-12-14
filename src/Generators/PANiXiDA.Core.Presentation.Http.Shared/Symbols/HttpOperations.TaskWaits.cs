using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static bool IsFrameworkTaskWait(IInvocationOperation call, Compilation compilation) =>
        call.TargetMethod.Name is nameof(Task.Wait) or nameof(Task.WaitAll)
        && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task));

    private static IOperation FrameworkWaitTask(IInvocationOperation call, CancellationToken cancellationToken) =>
        call.TargetMethod.Name == nameof(Task.WaitAll) ? call : ResolveLocalValue(call.Instance, cancellationToken) ?? call.Instance!;

    private static (IOperation? Task, FaultType? WaitFault) ObserveFrameworkWait(IInvocationOperation wait, Compilation compilation,
        Func<IOperation, IOperation> resolve, CancellationToken cancellationToken)
    {
        var timeout = WaitTimeout(wait, compilation, resolve);
        if (timeout is < Timeout.Infinite)
        {
            return (null, new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.ArgumentOutOfRangeException), isExact: true));
        }

        var task = FrameworkWaitTask(wait, cancellationToken);
        var joinsTasks = wait.TargetMethod.Name == nameof(Task.WaitAll);
        var cancelRequested = WaitCancellation(wait, compilation, resolve);
        if (cancelRequested is false)
        {
            return (task, null);
        }

        var state = joinsTasks ? WaitTaskState.Unknown : WaitedTaskState(task, compilation, resolve);
        if (!joinsTasks && !MayCancelWait(timeout, state))
        {
            return (task, null);
        }

        var cancellation = new FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.OperationCanceledException), isExact: true);
        return (cancelRequested is true && (joinsTasks || state == WaitTaskState.Canceled) ? null : task, cancellation);
    }

    private static bool MayCancelWait(int? timeout, WaitTaskState state) =>
        state is WaitTaskState.Canceled or WaitTaskState.Unknown
        || state == WaitTaskState.Pending && timeout != 0;

    private static WaitTaskState WaitedTaskState(IOperation task, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        var value = resolve(task);
        if (TaskValueBranches(value, resolve) is { } alternatives)
        {
            var states = alternatives.Select(operand => WaitedTaskState(operand, compilation, resolve)).Distinct().Take(2).ToArray();
            return states.Length == 1 ? states[0] : WaitTaskState.Unknown;
        }

        return KnownWaitedTaskState(value, compilation, resolve);
    }

    private static WaitTaskState KnownWaitedTaskState(IOperation task, Compilation compilation, Func<IOperation, IOperation> resolve) =>
        task switch
        {
            IInvocationOperation call when IsFrameworkAwaitable(call.TargetMethod.ContainingType, compilation) =>
                FrameworkWaitedTaskState(call, compilation, resolve),
            IPropertyReferenceOperation property when IsCompletedFrameworkTask(property, compilation) => WaitTaskState.Completed,
            IPropertyReferenceOperation { Property.Name: nameof(TaskCompletionSource<>.Task), Instance: IObjectCreationOperation source }
                when IsFreshTaskSource(source, compilation) => WaitTaskState.Pending,
            _ => WaitTaskState.Unknown
        };

    private static WaitTaskState FrameworkWaitedTaskState(IInvocationOperation call, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        if (call.TargetMethod.Name == nameof(Task.Delay))
        {
            return IsCanceledDelay(call, compilation, resolve) ? WaitTaskState.Canceled : WaitTaskState.Unknown;
        }

        return call.TargetMethod.Name switch
        {
            nameof(Task.FromCanceled) => WaitTaskState.Canceled,
            nameof(Task.FromException) or nameof(Task.FromResult) => WaitTaskState.Completed,
            _ => WaitTaskState.Unknown
        };
    }

    private static bool IsFreshTaskSource(IObjectCreationOperation source, Compilation compilation) =>
        HttpSymbols.Same(source.Type, compilation.GetTypeByMetadataName(HttpMetadataNames.TaskCompletionSource))
        || HttpSymbols.Same(source.Type!.OriginalDefinition, compilation.GetTypeByMetadataName(HttpMetadataNames.TaskCompletionSourceOfValue));

    private enum WaitTaskState
    {
        Unknown,
        Completed,
        Canceled,
        Pending
    }
}
