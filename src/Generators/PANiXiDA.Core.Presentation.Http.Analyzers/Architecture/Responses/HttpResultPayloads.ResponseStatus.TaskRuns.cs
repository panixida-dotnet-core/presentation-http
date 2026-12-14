using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ObservedScheduledResponseCanFault(IInvocationOperation call, ResponseScope origin, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes, HttpOperations.TaskObservation observation)
    {
        var compilation = symbols.Compilation;
        var (callback, flattens, cancellation) = HttpOperations.ScheduledTask(call, compilation, operand => ResponseArgumentOrigin(operand, origin));
        if (cancellation is not false && escapes(HttpOperations.CanceledTaskFault(compilation)))
        {
            return true;
        }

        if (cancellation is true)
        {
            return false;
        }

        var invocation = new ResponseInvocation(call, origin, matchesAnyTarget: true);
        if (InspectResponseDelegate(callback, origin, invocation, inspected, target => !HttpSymbols.MethodImplementation(target.Method).IsAsync
                && InspectResponseMethod(target, inspected, declaration => ObservedResponseBodyCanFault(declaration,
                    compilation.GetSemanticModel(declaration.SyntaxTree), target, inspected, escapes))))
        {
            return true;
        }

        var returnedObservation = flattens ? observation : observation.WithResultDepth(observation.ResultDepth - 1);
        var returned = new ResponseInvocation(call, origin, readsReturnValue: true, matchesAnyTarget: true);
        return returnedObservation.ResultDepth >= 0 && InspectResponseDelegate(callback, origin, returned, inspected,
            target => InspectResponseMethod(target, inspected, declaration => ObservedResponseMethodCanFault(declaration, target, inspected, escapes, returnedObservation)));
    }
}
