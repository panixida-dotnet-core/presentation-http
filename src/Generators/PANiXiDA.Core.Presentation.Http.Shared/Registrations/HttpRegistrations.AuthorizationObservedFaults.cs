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

    private IEnumerable<HttpOperations.FaultType> ObservedTaskFaultTypes(ScopedOperation task)
    {
        var origin = ScopedOrigin(task, expandFactories: false);
        if (HttpOperations.TaskValueAlternatives(origin.Operation, symbols.Compilation, operand => BoundMappingOperand(origin.Scope, operand)) is { } alternatives)
        {
            return alternatives.SelectMany(value => ObservedTaskFaultTypes(origin.With(value)));
        }

        if (origin.Operation is IInvocationOperation invocation)
        {
            if (HttpOperations.FrameworkTaskFault(invocation, symbols.Compilation, operand => BoundMappingOperand(origin.Scope, operand)) is { } fault)
            {
                return [fault];
            }

            if (HttpOperations.IsTaskAggregate(invocation, symbols.Compilation))
            {
                return HttpOperations.ObservedAggregateTaskMembers(invocation, symbols.Compilation, origin.Scope, MappingTaskCollectionSources,
                        (operand, scope) => BoundMappingOperand(scope, operand), cancellationToken)
                    .SelectMany(member => ObservedTaskFaultTypes(new ScopedOperation(member.Scope, member.Operation)));
            }
        }

        return ObservedMappingSources(origin.Operation, origin.Scope).SelectMany(ObservedMethodFaultTypes);
    }

    private IEnumerable<HttpOperations.FaultType> ObservedMethodFaultTypes(MappingScope scope) => HttpSymbols.MethodImplementation(scope.Method).IsAsync
        ? MappingFaultsBefore(scope).Select(fault => fault.Type)
        : ReachableReturnedValues(scope).SelectMany(ObservedTaskFaultTypes);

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
