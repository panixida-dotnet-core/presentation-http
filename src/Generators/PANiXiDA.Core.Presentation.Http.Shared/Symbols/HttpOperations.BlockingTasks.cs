using System.Runtime.CompilerServices;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IOperation? BlockingTask(IInvocationOperation call, Compilation compilation, CancellationToken cancellationToken)
    {
        if (IsBlockingTaskJoin(call, compilation))
        {
            return call;
        }

        if (call.TargetMethod.Name == nameof(Task.Wait) && call.TargetMethod.Parameters.IsEmpty
            && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task)))
        {
            return ResolveLocalValue(call.Instance, cancellationToken);
        }

        if (call.TargetMethod.Name != nameof(TaskAwaiter.GetResult)
            || ResolveLocalValue(call.Instance, cancellationToken) is not IInvocationOperation awaiter
            || awaiter.TargetMethod.Name != nameof(Task.GetAwaiter))
        {
            return null;
        }

        var operand = ResolveLocalValue(awaiter.Instance, cancellationToken);
        if (IsFrameworkAwaitable(awaiter.TargetMethod.ContainingType, compilation))
        {
            return operand;
        }

        return operand is IInvocationOperation configure && IsFrameworkConfigureAwait(configure, compilation)
            && configure.TargetMethod.Parameters[0].Type.SpecialType == SpecialType.System_Boolean
            ? ResolveLocalValue(configure.Instance, cancellationToken) : null;
    }

    private static bool IsBlockingTaskJoin(IInvocationOperation call, Compilation compilation) =>
        call.TargetMethod.Name == nameof(Task.WaitAll) && call.TargetMethod.Parameters.Length == 1
        && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task));
}
