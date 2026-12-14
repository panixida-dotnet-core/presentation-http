using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string MillisecondsTimeoutParameter = "millisecondsTimeout";
    private const string MillisecondsDelayParameter = "millisecondsDelay";
    private const string TimeoutParameter = "timeout";
    private const string CancellationTokenParameter = "cancellationToken";

    private static int? WaitTimeout(IInvocationOperation wait, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        if (Argument(wait, MillisecondsTimeoutParameter) is { Value: var milliseconds })
        {
            return BoundConstant(milliseconds, resolve).Value as int?;
        }

        return Argument(wait, TimeoutParameter) is { Value: var duration }
            ? TimeSpanWaitTimeout(resolve(duration), compilation) : Timeout.Infinite;
    }

    private static int? TimeSpanWaitTimeout(IOperation duration, Compilation compilation) => duration switch
    {
        IFieldReferenceOperation { Field: { Name: nameof(Timeout.InfiniteTimeSpan) } field }
            when HttpSymbols.Same(field.ContainingType, compilation.GetTypeByMetadataName(HttpMetadataNames.Timeout)) => Timeout.Infinite,
        IFieldReferenceOperation { Field: { Name: nameof(TimeSpan.Zero) } field }
            when HttpSymbols.Same(field.ContainingType, compilation.GetTypeByMetadataName(HttpMetadataNames.TimeSpan)) => 0,
        _ => null
    };

    private static bool IsCanceledDelay(IInvocationOperation call, Compilation compilation, Func<IOperation, IOperation> resolve) =>
        WaitCancellation(call, compilation, resolve) is true
        && (Argument(call, MillisecondsDelayParameter) is not { Value: var delay }
            || BoundConstant(delay, resolve).Value is not int milliseconds || milliseconds >= Timeout.Infinite);

    private static bool? WaitCancellation(IInvocationOperation wait, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        return Argument(wait, CancellationTokenParameter) is { Value: var argument } ? TaskCancellation(argument, compilation, resolve) : false;
    }

    private static bool? TaskCancellation(IOperation argument, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        var token = resolve(argument);
        if (!MayBeCanceled(token, compilation, resolve))
        {
            return false;
        }

        return token is IObjectCreationOperation creation ? BoundBoolean(creation.Arguments[0].Value, resolve) : null;
    }
}
