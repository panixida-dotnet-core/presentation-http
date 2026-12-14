using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<IOperation>? TaskValueAlternatives(IOperation value, Func<IOperation, IOperation> resolve) => value switch
    {
        IConditionalOperation choice => ConditionalTaskValues(choice, resolve),
        ISwitchExpressionOperation selection => ReachableSwitchArms(selection, resolve).Select(arm => arm.Value),
        ICoalesceOperation coalesce => CoalesceOperands(coalesce, resolve(coalesce.Value)),
        _ => null
    };

    private static IOperation[] ConditionalTaskValues(IConditionalOperation choice, Func<IOperation, IOperation> resolve) =>
        BoundBoolean(choice.Condition, resolve) is { } selected
            ? [SelectedBranch(choice, selected)!] : [choice.WhenTrue, choice.WhenFalse!];
}
