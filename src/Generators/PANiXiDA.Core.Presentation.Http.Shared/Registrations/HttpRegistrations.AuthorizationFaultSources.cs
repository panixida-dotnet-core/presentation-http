using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<MappingScope> SynchronousFaultSources(MappingScope scope, SyntaxNode? registration, SyntaxNode? policy) =>
        MappingBodies(scope).SelectMany(body => HttpOperations.BoundCalls(body, operand => BoundMappingOperand(scope, operand)))
            .Where(call => OccursBetween(call.Syntax, registration, policy))
            .SelectMany(call => call is IObjectCreationOperation creation
                ? InspectFaultSource(scope, creation, creation.Constructor!, scope) : FaultSources(scope, (IInvocationOperation)call))
            .Where(source => !HttpSymbols.MethodImplementation(source.Method).IsAsync);

    private IEnumerable<MappingScope> FaultSources(MappingScope scope, IInvocationOperation call)
    {
        if (scope.Helpers.TryGetValue(call.Syntax.Span, out var helpers))
        {
            return helpers;
        }

        var method = call.TargetMethod;
        var lexicalParent = scope;
        if (method.MethodKind == MethodKind.DelegateInvoke)
        {
            var origin = ScopedOrigin(new ScopedOperation(scope, HttpOperations.DelegateReceiver(call)));
            if (origin.Operation is not IMethodReferenceOperation reference)
            {
                return [];
            }

            method = reference.Method;
            lexicalParent = origin.Scope;
        }

        return InspectFaultSource(scope, call, method, lexicalParent);
    }

    private IEnumerable<MappingScope> InspectFaultSource(MappingScope scope, IOperation call, IMethodSymbol method, MappingScope lexicalParent)
    {
        return !HttpSymbols.MethodImplementation(method).IsIterator && HttpOperations.CanInspectImplementation(method, symbols.Compilation)
            && !IsActiveMappingCall(method, scope, call, lexicalParent)
            ? [MappingCalls(method, scope, call, lexicalParent: lexicalParent)] : [];
    }
}
