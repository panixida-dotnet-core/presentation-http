using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool IsResponseStatusProperty(IPropertyReferenceOperation property) => property.Property.Name == StatusCodeProperty
        && HttpSymbols.Same(property.Property.ContainingType, httpResponse);

    private bool MayMutateResponseStatus(IOperation? operation, ResponseScope scope) => operation switch
    {
        ICompoundAssignmentOperation assignment => MutatesStatusTarget(assignment.Target, scope),
        IIncrementOrDecrementOperation update => MutatesStatusTarget(update.Target, scope),
        IDeconstructionAssignmentOperation deconstruction => MutatesStatusTarget(deconstruction.Target, scope),
        _ => false
    };

    private bool MutatesStatusTarget(IOperation target, ResponseScope scope) => target switch
    {
        ITupleOperation tuple => tuple.Elements.Any(element => MutatesStatusTarget(element, scope)),
        IPropertyReferenceOperation property when IsResponseStatusProperty(property) => TargetsHandlerResponse(property.Instance!, scope) is not false,
        _ => false
    };

    private bool MayAssignOkStatus(IOperation operation, ResponseScope scope)
    {
        IOperation Resolve(IOperation operand) => ResponseArgumentOrigin(operand, scope);

        if (HttpOperations.BoundConstant(operation, Resolve) is { HasValue: true, Value: int code })
        {
            return code == HttpConventions.OkStatusCode;
        }

        return Resolve(operation) switch
        {
            IConditionalOperation conditional => ConditionalStatusCanBeOk(conditional, scope),
            ISwitchExpressionOperation selection => HttpOperations.ReachableSwitchArms(selection, Resolve)
                .Any(arm => MayAssignOkStatus(arm.Value, scope)),
            IThrowOperation => false,
            _ => true
        };
    }

    private bool ConditionalStatusCanBeOk(IConditionalOperation conditional, ResponseScope scope)
    {
        var choice = HttpOperations.BoundBoolean(conditional.Condition, operand => ResponseArgumentOrigin(operand, scope));
        return choice != false && MayAssignOkStatus(conditional.WhenTrue, scope)
            || choice != true && MayAssignOkStatus(conditional.WhenFalse!, scope);
    }
}
