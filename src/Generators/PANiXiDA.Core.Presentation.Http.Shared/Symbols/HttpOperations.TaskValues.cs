using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<IOperation>? TaskValueAlternatives(IOperation value, Compilation compilation, Func<IOperation, IOperation> resolve) =>
        value is IObjectCreationOperation creation ? WrappedTaskValue(creation, compilation) : TaskValueBranches(value, resolve);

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
        resolved is IArrayCreationOperation or ICollectionExpressionOperation { Type: IArrayTypeSymbol }
            ? [coalesce.Value] : CoalesceOperands(coalesce, resolved);

    private static IOperation[]? WrappedTaskValue(IObjectCreationOperation creation, Compilation compilation)
    {
        var type = creation.Type!.OriginalDefinition;
        if (!HttpSymbols.Same(type, compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTask))
            && !HttpSymbols.Same(type, compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTaskOfValue)))
        {
            return null;
        }

        return creation.Arguments.FirstOrDefault(argument => argument.Parameter!.Name == HttpMemberNames.TaskParameter) is { } task
            ? [task.Value] : [];
    }
}
