using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<IOperation>? TaskValueAlternatives(IOperation value, Compilation compilation, Func<IOperation, IOperation> resolve) =>
        value switch
        {
            IObjectCreationOperation creation => WrappedTaskValue(creation, compilation),
            IInvocationOperation conversion when ValueTaskAsTaskReceiver(conversion, compilation) is { } task => [task],
            _ => TaskValueBranches(value, resolve)
        };

    internal static IOperation? ValueTaskAsTaskReceiver(IInvocationOperation call, Compilation compilation) =>
        call.TargetMethod.Name == nameof(ValueTask.AsTask) && IsFrameworkValueTask(call.TargetMethod.ContainingType, compilation)
            ? call.Instance : null;

    internal static IOperation? FrameworkUnwrappedTask(IInvocationOperation call, Compilation compilation) =>
        call.TargetMethod.Name == nameof(TaskExtensions.Unwrap) && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.TaskExtensions))
            ? Receiver(call) : null;

    internal static IOperation? FrameworkTaskResult(IOperation value, Compilation compilation) => value switch
    {
        IInvocationOperation { TargetMethod: { IsStatic: true, Name: nameof(Task.FromResult) } method } call
            when IsFrameworkAwaitable(method.ContainingType, compilation) => call.Arguments[0].Value,
        IObjectCreationOperation creation when IsFrameworkValueTask(creation.Type!, compilation) =>
            creation.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == HttpMemberNames.TaskResultParameter)?.Value,
        _ => null
    };

    private static IEnumerable<IOperation>? TaskValueBranches(IOperation value, Func<IOperation, IOperation> resolve) => value switch
    {
        IConditionalOperation choice => ConditionalTaskValues(choice, resolve),
        ISwitchExpressionOperation selection => ReachableSwitchArms(selection, resolve).Select(arm => arm.Value),
        ICoalesceOperation coalesce => CoalescedTaskValues(coalesce, resolve(coalesce.Value)),
        _ => null
    };

    private static IOperation[] ConditionalTaskValues(IConditionalOperation choice, Func<IOperation, IOperation> resolve) =>
        BoundBoolean(choice.Condition, resolve) is { } selected
            ? [SelectedBranch(choice, selected)!] : [choice.WhenTrue, choice.WhenFalse!];

    private static IOperation[] CoalescedTaskValues(ICoalesceOperation coalesce, IOperation resolved) =>
        resolved is IArrayCreationOperation or ICollectionExpressionOperation { ConstructMethod: not { IsStatic: true } }
            ? [coalesce.Value] : CoalesceOperands(coalesce, resolved);

    private static IOperation[]? WrappedTaskValue(IObjectCreationOperation creation, Compilation compilation)
    {
        if (!IsFrameworkValueTask(creation.Type!, compilation))
        {
            return null;
        }

        return creation.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == HttpMemberNames.TaskParameter) is { } task
            ? [task.Value] : [];
    }

    private static bool IsFrameworkValueTask(ITypeSymbol type, Compilation compilation) =>
        HttpSymbols.Same(type.OriginalDefinition, compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTask))
        || HttpSymbols.Same(type.OriginalDefinition, compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTaskOfValue));
}
