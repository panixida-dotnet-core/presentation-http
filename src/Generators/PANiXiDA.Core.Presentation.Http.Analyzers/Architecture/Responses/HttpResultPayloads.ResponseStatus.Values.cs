using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool IsResponseStatusProperty(IPropertyReferenceOperation property) => property.Property.Name == StatusCodeProperty
        && HttpSymbols.Same(property.Property.ContainingType, httpResponse);

    private bool AssignmentWritesResponseStatus(ISimpleAssignmentOperation assignment, IPropertyReferenceOperation property,
        ResponseScope scope, List<ResponseScope> inspected, bool mayWriteOk)
    {
        if (!IsResponseStatusProperty(property))
        {
            return property.Property.SetMethod is { } setter
                && InvocationWritesResponseStatus(new ResponseInvocation(assignment, scope, setter, mayWriteOk), inspected);
        }

        var target = TargetsHandlerResponse(property.Instance!, scope);
        return (mayWriteOk ? target is not false : target is true) && MayAssignOkStatus(assignment.Value, scope) == mayWriteOk;
    }

    private bool MayMutateResponseStatus(IOperation? operation, ResponseScope scope) => operation switch
    {
        ICompoundAssignmentOperation assignment => MutatesStatusTarget(assignment.Target, scope),
        IIncrementOrDecrementOperation update => MutatesStatusTarget(update.Target, scope),
        _ => false
    };

    private bool MutatesStatusTarget(IOperation target, ResponseScope scope) => target is IPropertyReferenceOperation property
        && IsResponseStatusProperty(property) && TargetsHandlerResponse(property.Instance!, scope) is not false;

    private bool DeconstructionWritesResponseStatus(IDeconstructionAssignmentOperation assignment, ResponseScope scope, bool mayWriteOk)
    {
        var (value, origin) = ResolveResponseArgument(assignment.Value, scope);
        var writesStatus = false;
        foreach (var property in DeconstructionProperties(assignment.Target).Where(IsResponseStatusProperty))
        {
            var target = TargetsHandlerResponse(property.Instance!, scope);
            if (target is false)
            {
                continue;
            }

            var element = HttpOperations.FindDeconstructedValue(property, assignment.Target, value);
            var canAssignOk = element is null || MayAssignOkStatus(element, origin);
            if (target is true || canAssignOk)
            {
                writesStatus = canAssignOk == mayWriteOk;
            }
        }

        return writesStatus;
    }

    private static IEnumerable<IPropertyReferenceOperation> DeconstructionProperties(IOperation target) => target switch
    {
        ITupleOperation tuple => tuple.Elements.SelectMany(DeconstructionProperties),
        IPropertyReferenceOperation property => [property],
        _ => []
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
