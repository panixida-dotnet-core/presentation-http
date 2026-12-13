using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool MayAssignOkStatus(IOperation operation, ResponseScope scope)
    {
        return ResponseArgumentOrigin(operation, scope) switch
        {
            { ConstantValue: { HasValue: true, Value: int code } } => code == HttpConventions.OkStatusCode,
            IConditionalOperation conditional => ConditionalStatusCanBeOk(conditional, scope),
            ISwitchExpressionOperation selection => HttpOperations.ReachableSwitchArms(selection, operand => ResponseArgumentOrigin(operand, scope))
                .Any(arm => MayAssignOkStatus(arm.Value, scope)),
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

    private bool? ConditionValue(IOperation condition, ResponseScope scope) =>
        ResponseArgumentOrigin(condition, scope).ConstantValue.Value as bool?;
}
