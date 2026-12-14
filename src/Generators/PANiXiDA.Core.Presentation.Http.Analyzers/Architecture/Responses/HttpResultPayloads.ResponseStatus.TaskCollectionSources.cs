using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private List<(IOperation Operation, ResponseScope Scope)> ResponseTaskCollectionSources(IOperation operation,
        ResponseScope scope, List<ResponseScope> inspected)
    {
        if (operation is IParameterReferenceOperation parameter)
        {
            return [ResolveResponseParameter(parameter, scope, resolveArgument: false)];
        }

        var values = new List<(IOperation Operation, ResponseScope Scope)>();
        var invocation = operation is IPropertyReferenceOperation property
            ? new ResponseInvocation(property, scope, property.Property.GetMethod!)
            : new ResponseInvocation(operation, scope, readsReturnValue: true, matchesAnyTarget: true);
        _ = InspectResponseInvocation(invocation, inspected, target => !IsActiveResponseTaskCollection(target)
            && InspectResponseMethod(target, inspected, declaration =>
            {
                values.AddRange(ReturnedResponseValues(declaration, target).Select(value => (value, target)));
                return false;
            }));
        return values;
    }

    private bool IsActiveResponseTaskCollection(ResponseScope target)
    {
        var invocation = target.Invocation!;
        for (var current = invocation.Scope; current.Invocation is { } parent; current = parent.Scope)
        {
            if (SameResponseInvocation(current, target, invocation))
            {
                return true;
            }
        }

        return false;
    }
}
