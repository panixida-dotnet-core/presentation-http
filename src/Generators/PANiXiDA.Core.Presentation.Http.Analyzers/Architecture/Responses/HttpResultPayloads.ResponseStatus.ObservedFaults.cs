using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ResponseObservationCanFault(IOperation observation, ResponseScope scope, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes)
    {
        var compilation = symbols.Compilation;
        var (observedTask, waitFault) = HttpOperations.ObservedTask(observation, compilation, operand => ResponseArgumentOrigin(operand, scope), cancellationToken);
        return waitFault is { } failure && escapes(failure)
            || observedTask is not null && ObservedResponseTaskCanFault(observedTask, scope, inspected,
                type => escapes(HttpOperations.TaskObservationFault(observation, type, compilation)));
    }

    private bool ObservedResponseTaskCanFault(IOperation observedTask, ResponseScope scope, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes)
    {
        var (operation, origin) = ResolveResponseArgument(observedTask, scope);
        if (HttpOperations.TaskValueAlternatives(operation, symbols.Compilation, operand => ResponseArgumentOrigin(operand, origin)) is { } alternatives)
        {
            return alternatives.Any(value => ObservedResponseTaskCanFault(value, origin, inspected, escapes));
        }

        if (operation is not IInvocationOperation call)
        {
            return false;
        }

        if (HttpOperations.FrameworkTaskFault(call, symbols.Compilation, operand => ResponseArgumentOrigin(operand, origin)) is { } fault)
        {
            return escapes(fault);
        }

        if (HttpOperations.IsTaskAggregate(call, symbols.Compilation))
        {
            var members = HttpOperations.AggregateTaskValues(HttpOperations.AggregateTaskArgument(call), origin,
                (parameter, parameterScope) => ResolveResponseParameter(parameter, parameterScope, resolveArgument: false), cancellationToken);
            return HttpOperations.CanObserveAggregateTaskFaults(call, symbols.Compilation, members, origin, ResponseArgumentOrigin)
                && members.Any(member => HttpOperations.AwaitedValue(member.Operation, symbols.Compilation, cancellationToken) is { } value
                    && ObservedResponseTaskCanFault(value, member.Scope, inspected, escapes));
        }

        return InspectResponseInvocation(new ResponseInvocation(call, origin, readsReturnValue: true, matchesAnyTarget: true), inspected,
            target => InspectResponseMethod(target, inspected, declaration => ObservedResponseMethodCanFault(declaration, target, inspected, escapes)));
    }

    private bool ObservedResponseMethodCanFault(SyntaxNode declaration, ResponseScope target, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        if (HttpSymbols.MethodImplementation(target.Method).IsAsync)
        {
            return HasResponseFault(declaration, model, target, inspected, _ => true,
                (site, type) => !HandlesResponseFault(site, declaration, model, target, type) && escapes(type));
        }

        return ResponseReturnValues(ResponseBody(declaration, model), target)
            .Any(value => ObservedResponseTaskCanFault(value, target, inspected, escapes));
    }
}
