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
        Func<HttpOperations.FaultType, bool> escapes, HttpOperations.TaskObservation observation = default)
    {
        var (operation, origin) = ResolveResponseArgument(observedTask, scope);
        if (HttpOperations.ObservedTaskField(operation, symbols.Compilation, observation, cancellationToken) is { } field)
        {
            return ObservedResponseTaskCanFault(field.Value, origin, inspected, escapes, field.Observation);
        }

        if (observation.ResultDepth > 0 && HttpOperations.FrameworkTaskResult(operation, symbols.Compilation) is { } result)
        {
            return ObservedResponseTaskCanFault(result, origin, inspected, escapes, observation.WithResultDepth(observation.ResultDepth - 1));
        }

        if (HttpOperations.TaskValueAlternatives(operation, symbols.Compilation, operand => ResponseArgumentOrigin(operand, origin)) is { } alternatives)
        {
            return alternatives.Any(value => ObservedResponseTaskCanFault(value, origin, inspected, escapes, observation));
        }

        return operation is IInvocationOperation call
            ? ObservedResponseInvocationCanFault(call, origin, inspected, escapes, observation)
            : ObservedResponseSourceCanFault(operation, origin, inspected, escapes, observation);
    }

    private bool ObservedResponseInvocationCanFault(IInvocationOperation call, ResponseScope origin, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes, HttpOperations.TaskObservation observation)
    {
        var compilation = symbols.Compilation;
        if (HttpOperations.FrameworkUnwrappedTask(call, compilation) is { } outer)
        {
            return ObservedResponseTaskCanFault(outer, origin, inspected, escapes, observation.WithResultDepth(observation.ResultDepth + 1));
        }

        if (HttpOperations.ObservedAsyncWait(call, compilation, operand => ResponseArgumentOrigin(operand, origin)) is { } wait)
        {
            return wait.Faults.Any(escapes)
                || wait.Task is { } receiverTask && ObservedResponseTaskCanFault(receiverTask, origin, inspected, escapes, observation);
        }

        if (HttpOperations.FrameworkTaskFault(call, compilation, operand => ResponseArgumentOrigin(operand, origin)) is { } fault)
        {
            return escapes(fault);
        }

        if (HttpOperations.IsFrameworkTaskScheduling(call, compilation))
        {
            return ObservedScheduledResponseCanFault(call, origin, inspected, escapes, observation);
        }

        if (HttpOperations.IsTaskAggregate(call, compilation))
        {
            return HttpOperations.ObservedAggregateTaskMembers(call, compilation, origin,
                    (source, memberScope) => ResponseTaskCollectionSources(source, memberScope, inspected),
                    ResponseArgumentOrigin, observation, cancellationToken)
                .Any(member => HttpOperations.ResolveLocalValue(member.Operation, cancellationToken) is { } value
                    && ObservedResponseTaskCanFault(value, member.Scope, inspected, escapes, member.Observation));
        }

        return ObservedResponseSourceCanFault(call, origin, inspected, escapes, observation);
    }

    private bool ObservedResponseSourceCanFault(IOperation operation, ResponseScope origin, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes, HttpOperations.TaskObservation observation) =>
        InspectObservedResponseSource(operation, origin, inspected,
            target => InspectResponseMethod(target, inspected, declaration =>
                ObservedResponseMethodCanFault(declaration, target, inspected, escapes, observation)));

    private bool ObservedResponseMethodCanFault(SyntaxNode declaration, ResponseScope target, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes, HttpOperations.TaskObservation observation)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var asynchronous = HttpSymbols.MethodImplementation(target.Method).IsAsync;
        if (asynchronous && ObservedResponseBodyCanFault(declaration, model, target, inspected, escapes))
        {
            return true;
        }

        return (!asynchronous || observation.ResultDepth > 0) && ResponseReturnValues(ResponseBody(declaration, model), target)
            .Any(value => ObservedResponseTaskCanFault(value, target, inspected, escapes, asynchronous ? observation.WithResultDepth(observation.ResultDepth - 1) : observation));
    }

    private bool ObservedResponseBodyCanFault(SyntaxNode declaration, SemanticModel model, ResponseScope target, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes) => HasResponseFault(declaration, model, target, inspected, _ => true,
        (site, type) => !HandlesResponseFault(site, declaration, model, target, type) && escapes(type));
}
