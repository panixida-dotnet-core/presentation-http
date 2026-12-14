using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static bool IsFrameworkTaskRun(IInvocationOperation call, Compilation compilation) =>
        call.TargetMethod.Name == nameof(Task.Run) && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task));

    internal static (IOperation Callback, bool Flattens, bool? Cancellation) ScheduledTask(IInvocationOperation call, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        var callback = call.Arguments.First(argument => argument.Parameter!.Ordinal == 0);
        var delegateType = (INamedTypeSymbol)callback.Parameter!.Type;
        var flattens = HttpSymbols.Same(delegateType.DelegateInvokeMethod!.ReturnType, call.Type);
        return (callback.Value, flattens, WaitCancellation(call, compilation, resolve));
    }
}
