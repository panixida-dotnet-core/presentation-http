using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<(SyntaxNode Site, HttpOperations.FaultType Type)> ObservedMappingFaults(MappingScope scope, SyntaxNode? registration, SyntaxNode? policy) =>
        MappingFaultBodies(scope).SelectMany(body => HttpOperations.BoundTaskObservations(body, operand => BoundMappingOperand(scope, operand)))
            .Where(observation => OccursBetween(observation.Syntax, registration, policy))
            .SelectMany(observation => FaultsAtObservation(scope, observation));

    private IEnumerable<(SyntaxNode Site, HttpOperations.FaultType Type)> FaultsAtObservation(MappingScope scope, IOperation observation)
    {
        var compilation = symbols.Compilation;
        var (task, waitFault) = HttpOperations.ObservedTask(observation, compilation, operand => BoundMappingOperand(scope, operand), cancellationToken);
        IEnumerable<HttpOperations.FaultType> faults = task is null ? [] : ObservedTaskFaultTypes(new ScopedOperation(scope, task));
        var atObservation = faults.Select(fault =>
            (observation.Syntax, HttpOperations.TaskObservationFault(observation, fault, compilation)));
        return waitFault is { } failure ? atObservation.Prepend((observation.Syntax, failure)) : atObservation;
    }

    private IEnumerable<HttpOperations.FaultType> ObservedTaskFaultTypes(ScopedOperation task, int resultDepth = 0)
    {
        var origin = ScopedOrigin(task, expandFactories: false);
        if (resultDepth > 0 && HttpOperations.FrameworkTaskResult(origin.Operation, symbols.Compilation) is { } result)
        {
            return ObservedTaskFaultTypes(origin.With(result), resultDepth - 1);
        }

        if (HttpOperations.TaskValueAlternatives(origin.Operation, symbols.Compilation, operand => BoundMappingOperand(origin.Scope, operand)) is { } alternatives)
        {
            return alternatives.SelectMany(value => ObservedTaskFaultTypes(origin.With(value), resultDepth));
        }

        return origin.Operation is IInvocationOperation invocation
            ? ObservedInvocationFaultTypes(invocation, origin, resultDepth)
            : ObservedSourceFaultTypes(origin, resultDepth);
    }

    private IEnumerable<HttpOperations.FaultType> ObservedInvocationFaultTypes(IInvocationOperation invocation, ScopedOperation origin, int resultDepth)
    {
        var compilation = symbols.Compilation;
        if (HttpOperations.FrameworkUnwrappedTask(invocation, compilation) is { } outer)
        {
            return ObservedTaskFaultTypes(origin.With(outer), resultDepth + 1);
        }

        if (HttpOperations.ObservedAsyncWait(invocation, compilation, operand => BoundMappingOperand(origin.Scope, operand)) is { } wait)
        {
            return wait.Task is { } task ? wait.Faults.Concat(ObservedTaskFaultTypes(origin.With(task), resultDepth)) : wait.Faults;
        }

        if (HttpOperations.FrameworkTaskFault(invocation, compilation, operand => BoundMappingOperand(origin.Scope, operand)) is { } fault)
        {
            return [fault];
        }

        if (HttpOperations.IsFrameworkTaskRun(invocation, compilation))
        {
            return ObservedScheduledMappingFaultTypes(invocation, origin, resultDepth);
        }

        if (HttpOperations.IsTaskAggregate(invocation, compilation))
        {
            return HttpOperations.ObservedAggregateTaskMembers(invocation, compilation, origin.Scope, MappingTaskCollectionSources,
                    (operand, scope) => BoundMappingOperand(scope, operand), cancellationToken)
                .SelectMany(member => ObservedTaskFaultTypes(new ScopedOperation(member.Scope, member.Operation)));
        }

        return ObservedSourceFaultTypes(origin, resultDepth);
    }

    private IEnumerable<HttpOperations.FaultType> ObservedSourceFaultTypes(ScopedOperation origin, int resultDepth) =>
        ObservedMappingSources(origin.Operation, origin.Scope).SelectMany(scope => ObservedMethodFaultTypes(scope, resultDepth));

    private IEnumerable<HttpOperations.FaultType> ObservedMethodFaultTypes(MappingScope scope, int resultDepth)
    {
        if (!HttpSymbols.MethodImplementation(scope.Method).IsAsync)
        {
            return ReachableReturnedValues(scope).SelectMany(value => ObservedTaskFaultTypes(value, resultDepth));
        }

        var faults = MappingFaultsBefore(scope).Select(fault => fault.Type);
        return resultDepth == 0 ? faults : faults.Concat(ReachableReturnedValues(scope)
            .SelectMany(value => ObservedTaskFaultTypes(value, resultDepth - 1)));
    }

    private IEnumerable<(IOperation Operation, MappingScope Scope)> MappingTaskCollectionSources(IOperation operation, MappingScope scope)
    {
        if (operation is IParameterReferenceOperation parameter)
        {
            return ParameterSource(scope, parameter) is { } source ? [(source.Operation, source.Scope)] : [];
        }

        return ObservedMappingSources(operation, scope).SelectMany(ReachableReturnedValues).Select(value => (value.Operation, value.Scope));
    }

    private IEnumerable<MappingScope> ObservedMappingSources(IOperation operation, MappingScope scope) => operation switch
    {
        IInvocationOperation call => ResultScopes(FaultSources(scope, call)),
        IPropertyReferenceOperation property => HttpOperations.PropertyGetters(property)
            .SelectMany(getter => ResultScopes(InspectFaultSource(scope, property, getter))),
        _ => []
    };
}
