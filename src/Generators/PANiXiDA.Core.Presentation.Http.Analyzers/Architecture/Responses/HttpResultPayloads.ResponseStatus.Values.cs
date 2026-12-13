using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool MayAssignOkStatus(IOperation operation, ResponseScope scope)
    {
        return ResponseArgumentOrigin(operation, scope) switch
        {
            { ConstantValue: { HasValue: true, Value: int code } } => code == HttpConventions.OkStatusCode,
            IConditionalOperation conditional => ConditionalStatusCanBeOk(conditional, scope),
            ISwitchExpressionOperation selection => ReachableStatusArms(selection, scope).Any(value => MayAssignOkStatus(value, scope)),
            IThrowOperation => false,
            _ => true
        };
    }

    private bool ConditionalStatusCanBeOk(IConditionalOperation conditional, ResponseScope scope)
    {
        var choice = ConditionValue(conditional.Condition, scope);
        return choice != false && MayAssignOkStatus(conditional.WhenTrue, scope)
            || choice != true && MayAssignOkStatus(conditional.WhenFalse!, scope);
    }

    private IEnumerable<IOperation> ReachableStatusArms(ISwitchExpressionOperation selection, ResponseScope scope)
    {
        var selected = ResponseArgumentOrigin(selection.Value, scope).ConstantValue;
        foreach (var arm in selection.Arms)
        {
            var guard = arm.Guard is null ? true : ConditionValue(arm.Guard, scope);
            var match = StatusPatternMatches(arm.Pattern, selected);
            if (guard == false || match == false)
            {
                continue;
            }

            yield return arm.Value;
            if (guard == true && match == true)
            {
                yield break;
            }
        }
    }

    private bool? ConditionValue(IOperation condition, ResponseScope scope) =>
        ResponseArgumentOrigin(condition, scope).ConstantValue.Value as bool?;

    private static bool? StatusPatternMatches(IPatternOperation pattern, Optional<object?> selected) => pattern switch
    {
        IDiscardPatternOperation => true,
        IConstantPatternOperation constant when selected.HasValue => Equals(selected.Value, constant.Value.ConstantValue.Value),
        _ => null
    };
}
