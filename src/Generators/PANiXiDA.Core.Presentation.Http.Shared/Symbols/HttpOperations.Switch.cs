using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<ISwitchExpressionArmOperation> ReachableSwitchArms(ISwitchExpressionOperation selection,
        Func<IOperation, IOperation> resolve)
    {
        var selected = resolve(selection.Value).ConstantValue;
        foreach (var arm in selection.Arms)
        {
            var guard = arm.Guard is null ? true : resolve(arm.Guard).ConstantValue.Value as bool?;
            var match = SwitchPatternMatches(arm.Pattern, selected);
            if (guard == false || match == false)
            {
                continue;
            }

            yield return arm;
            if (guard == true && match == true)
            {
                yield break;
            }
        }
    }

    private static bool? SwitchPatternMatches(IPatternOperation pattern, Optional<object?> selected) => pattern switch
    {
        IDiscardPatternOperation => true,
        IConstantPatternOperation constant when selected.HasValue => Equals(selected.Value, constant.Value.ConstantValue.Value),
        _ => null
    };
}
