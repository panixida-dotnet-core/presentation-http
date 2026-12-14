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
        var task = observation is IAwaitOperation awaited
            ? HttpOperations.AwaitedValue(awaited.Operation, compilation, cancellationToken)
            : HttpOperations.BlockingTask(observation, compilation, cancellationToken);
        if (task is null)
        {
            return [];
        }

        var aggregatesFaults = observation is IPropertyReferenceOperation or IInvocationOperation { TargetMethod.Name: nameof(Task.Wait) or nameof(Task.WaitAll) };
        return ObservedTaskFaultTypes(new ScopedOperation(scope, task)).Select(fault => (observation.Syntax, aggregatesFaults
            ? new HttpOperations.FaultType(compilation.GetTypeByMetadataName(HttpMetadataNames.AggregateException), isExact: true) : fault));
    }

    private IEnumerable<HttpOperations.FaultType> ObservedTaskFaultTypes(ScopedOperation task)
    {
        var origin = ScopedOrigin(task, expandFactories: false);
        if (origin.Operation is not IInvocationOperation invocation)
        {
            return [];
        }

        if (HttpOperations.IsTaskAggregate(invocation, symbols.Compilation))
        {
            return HttpOperations.AggregateTaskValues(invocation.Arguments[0].Value, cancellationToken)
                .SelectMany(member => ObservedTaskFaultTypes(origin.With(member)));
        }

        return ResultScopes(FaultSources(origin.Scope, invocation)).SelectMany(ObservedMethodFaultTypes);
    }

    private IEnumerable<HttpOperations.FaultType> ObservedMethodFaultTypes(MappingScope scope) => HttpSymbols.MethodImplementation(scope.Method).IsAsync
        ? MappingFaultsBefore(scope).Select(fault => fault.Type)
        : ReachableReturnedValues(scope).SelectMany(ObservedTaskFaultTypes);
}
