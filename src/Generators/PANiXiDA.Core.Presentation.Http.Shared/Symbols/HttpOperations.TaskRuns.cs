using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string TaskFactoryStateParameter = "state";

    internal static bool IsFrameworkTaskScheduling(IInvocationOperation call, Compilation compilation) => call.TargetMethod.Name switch
    {
        nameof(Task.Run) => IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task)),
        nameof(TaskFactory.StartNew) => IsFrameworkTaskFactory(call.TargetMethod.ContainingType.OriginalDefinition, compilation),
        _ => false
    };

    private static bool IsFrameworkTaskFactory(INamedTypeSymbol type, Compilation compilation) =>
        HttpSymbols.Same(type, compilation.GetTypeByMetadataName(HttpMetadataNames.TaskFactory))
        || HttpSymbols.Same(type, compilation.GetTypeByMetadataName(HttpMetadataNames.TaskFactoryOfValue));

    private static IOperation? TaskFactoryCallbackState(IInvocationOperation call) =>
        Argument(call, TaskFactoryStateParameter) is { Value: var state } && call.TargetMethod.Name == nameof(TaskFactory.StartNew)
        && IsFrameworkTaskFactory(call.TargetMethod.ContainingType.OriginalDefinition, call.SemanticModel!.Compilation)
            ? state : null;

    internal static (IOperation Callback, bool Flattens, bool? Cancellation) ScheduledTask(IInvocationOperation call, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        var callback = call.Arguments.First(argument => argument.Parameter!.Ordinal == 0);
        var delegateType = (INamedTypeSymbol)callback.Parameter!.Type;
        var flattens = HttpSymbols.Same(delegateType.DelegateInvokeMethod!.ReturnType, call.Type);
        return (callback.Value, flattens, ScheduledTaskCancellation(call, compilation, resolve));
    }

    private static bool? ScheduledTaskCancellation(IInvocationOperation call, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        if (call.TargetMethod.Name != nameof(TaskFactory.StartNew) || Argument(call, CancellationTokenParameter) is not null)
        {
            return WaitCancellation(call, compilation, resolve);
        }

        return Unwrap(resolve(call.Instance!)) switch
        {
            IPropertyReferenceOperation property when property.Property.Name == nameof(Task.Factory)
                && IsFrameworkAwaitable(property.Property.ContainingType, compilation) => false,
            IObjectCreationOperation creation => creation.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == CancellationTokenParameter)
                is { Value: var token } ? TaskCancellation(token, compilation, resolve) : false,
            _ => null
        };
    }
}
