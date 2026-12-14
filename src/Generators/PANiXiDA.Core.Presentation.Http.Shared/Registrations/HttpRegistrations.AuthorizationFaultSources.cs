using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<IOperation> MappingFaultBodies(MappingScope scope) =>
        HttpOperations.ConstructorInitializers(scope.Method, symbols.Compilation, cancellationToken).Concat(MappingBodies(scope));

    private IEnumerable<(MappingScope Scope, bool AwaitsResult)> MappingFaultSources(MappingScope scope, SyntaxNode? registration, SyntaxNode? policy) =>
        MappingFaultBodies(scope).SelectMany(body => HttpOperations.BoundCalls(body, symbols.Compilation, operand => BoundMappingOperand(scope, operand)))
            .Where(call => OccursBetween(HttpOperations.SourceCallSite(call.Operation), registration, policy))
            .SelectMany(call => (call.Operation is IInvocationOperation invocation && HttpSymbols.Same(invocation.TargetMethod, call.Method)
                ? FaultSources(scope, invocation) : InspectFaultSource(scope, call.Operation, call.Method))
                .Select(source => (Scope: source, call.AwaitsResult)))
            .Where(source => !HttpSymbols.MethodImplementation(source.Scope.Method).IsAsync || source.AwaitsResult);

    private IEnumerable<HttpOperations.FaultType> MappingSourceFaultTypes(MappingScope source, bool awaitsResult)
    {
        IEnumerable<HttpOperations.FaultType> faults = HttpSymbols.MethodImplementation(source.Method).IsAsync
            ? [] : MappingFaultsBefore(source).Select(fault => fault.Type);
        return awaitsResult ? faults.Concat(ObservedMethodFaultTypes(source, default)) : faults;
    }

    private IEnumerable<MappingScope> FaultSources(MappingScope scope, IInvocationOperation call)
    {
        if (scope.Helpers.TryGetValue(call.Syntax.Span, out var helpers))
        {
            return helpers;
        }

        return call.TargetMethod.MethodKind == MethodKind.DelegateInvoke ? [] : InspectFaultSource(scope, call, call.TargetMethod);
    }

    private IEnumerable<MappingScope> InspectFaultSource(MappingScope scope, IOperation call, IMethodSymbol method)
    {
        return !HttpSymbols.MethodImplementation(method).IsIterator
            && HttpOperations.CanInspectImplementation(method, symbols.Compilation, exactDispatch: HttpOperations.IsObservedAsyncDisposal(call))
            && !IsActiveMappingCall(method, scope, call, scope)
            ? [MappingCalls(method, scope, call)] : [];
    }
}
