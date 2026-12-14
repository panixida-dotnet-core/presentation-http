using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ObservedScheduledResponseCanFault(IInvocationOperation call, ResponseScope origin, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes, int resultDepth)
    {
        var compilation = symbols.Compilation;
        var run = HttpOperations.ScheduledTask(call, compilation, operand => ResponseArgumentOrigin(operand, origin));
        if (run.Cancellation is not false && escapes(HttpOperations.CanceledTaskFault(compilation)))
        {
            return true;
        }

        if (run.Cancellation is true)
        {
            return false;
        }

        var invocation = new ResponseInvocation(call, origin, matchesAnyTarget: true);
        if (InspectResponseDelegate(run.Callback, origin, invocation, inspected, target => !HttpSymbols.MethodImplementation(target.Method).IsAsync
                && InspectResponseMethod(target, inspected, declaration => ObservedResponseBodyCanFault(declaration,
                    compilation.GetSemanticModel(declaration.SyntaxTree), target, inspected, escapes))))
        {
            return true;
        }

        var depth = run.Flattens ? resultDepth : resultDepth - 1;
        var returned = new ResponseInvocation(call, origin, readsReturnValue: true, matchesAnyTarget: true);
        return depth >= 0 && InspectResponseDelegate(run.Callback, origin, returned, inspected,
            target => InspectResponseMethod(target, inspected, declaration => ObservedResponseMethodCanFault(declaration, target, inspected, escapes, depth)));
    }
}
