using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<HttpOperations.FaultType> ObservedScheduledMappingFaultTypes(IInvocationOperation invocation, ScopedOperation origin, HttpOperations.TaskObservation observation)
    {
        var compilation = symbols.Compilation;
        var (callback, flattens, cancellation) = HttpOperations.ScheduledTask(invocation, compilation, operand => BoundMappingOperand(origin.Scope, operand));
        var returned = flattens ? observation : observation.WithResultDepth(observation.ResultDepth - 1);
        IEnumerable<HttpOperations.FaultType> faults = cancellation is true ? []
            : DelegateScopes(origin.With(callback), origin.Scope, invocation).SelectMany(scope => ScheduledMappingFaultTypes(scope, returned));
        return cancellation is false ? faults : faults.Prepend(HttpOperations.CanceledTaskFault(compilation));
    }

    private IEnumerable<HttpOperations.FaultType> ScheduledMappingFaultTypes(MappingScope scope, HttpOperations.TaskObservation observation)
    {
        var method = HttpSymbols.MethodImplementation(scope.Method);
        var observeReturn = observation.ResultDepth >= 0 && !scope.DiscardsResult;
        if (method.IsAsync)
        {
            return !method.ReturnsVoid && observeReturn ? ObservedMethodFaultTypes(scope, observation) : [];
        }

        var faults = MappingFaultsBefore(scope).Select(fault => fault.Type);
        return observeReturn ? faults.Concat(ObservedMethodFaultTypes(scope, observation)) : faults;
    }
}
