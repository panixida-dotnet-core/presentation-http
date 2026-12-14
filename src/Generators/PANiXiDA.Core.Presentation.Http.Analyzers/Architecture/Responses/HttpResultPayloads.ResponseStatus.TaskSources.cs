using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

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
        _ = InspectObservedResponseSource(operation, scope, inspected, target => !IsActiveResponseTaskCollection(target)
            && InspectResponseMethod(target, inspected, declaration =>
            {
                values.AddRange(ReturnedResponseValues(declaration, target).Select(value => (value, target)));
                return false;
            }));
        return values;
    }

    private bool InspectObservedResponseSource(IOperation operation, ResponseScope scope, List<ResponseScope> inspected,
        Func<ResponseScope, bool> inspect) => operation switch
        {
            IInvocationOperation call =>
                InspectResponseInvocation(new ResponseInvocation(call, scope, readsReturnValue: true, matchesAnyTarget: true), inspected, inspect),
            IPropertyReferenceOperation property => HttpOperations.PropertyGetters(property)
                .Any(getter => InspectResponseInvocation(new ResponseInvocation(property, scope, getter), inspected, inspect)),
            _ => false
        };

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
