using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool SameResponseInvocation(ResponseScope active, IMethodSymbol method, ResponseInvocation current)
    {
        return HttpSymbols.Same(HttpSymbols.MethodDefinition(active.Method), HttpSymbols.MethodDefinition(method))
            && active.Invocation is { } previous
            && HttpOperations.SameSyntax(previous.Call, current.Call)
            && HttpOperations.SameArgumentOrigins(previous.Call, current.Call,
                operand => ResponseArgumentOrigin(operand, previous.Scope),
                operand => ResponseArgumentOrigin(operand, current.Scope));
    }

    private IOperation ResponseArgumentOrigin(IOperation operation, ResponseScope scope)
    {
        var operand = HttpOperations.ResolveLocalValue(operation, cancellationToken) ?? operation;
        if (operand is IParameterReferenceOperation parameter && HttpOperations.IsUnmodified(parameter, cancellationToken)
            && scope.FindInvocation((IMethodSymbol)parameter.Parameter.ContainingSymbol) is { } source)
        {
            return source.ArgumentsFor(parameter.Parameter).Select(value => ResponseArgumentOrigin(value, source.Scope))
                .DefaultIfEmpty(operand).First();
        }

        return operand;
    }

    private sealed class ResponseScope(IMethodSymbol method, ResponseScope? lexicalParent = null, ResponseInvocation? invocation = null,
        Func<IOperation, HttpHandlerValue>? resolver = null)
    {
        internal IMethodSymbol Method { get; } = method;
        internal ResponseInvocation? Invocation { get; } = invocation;
        internal Func<IOperation, HttpHandlerValue>? Resolver { get; } = resolver ?? lexicalParent?.Resolver;

        internal ResponseScope WithResolver(Func<IOperation, HttpHandlerValue>? binding) => new(Method, lexicalParent, Invocation, binding);

        internal ResponseInvocation? FindInvocation(IMethodSymbol owner)
        {
            return HttpSymbols.Same(HttpSymbols.MethodDefinition(Method), HttpSymbols.MethodDefinition(owner))
                ? Invocation : lexicalParent?.FindInvocation(owner);
        }
    }

    private sealed class ResponseInvocation(IInvocationOperation call, ResponseScope scope)
    {
        internal IInvocationOperation Call { get; } = call;
        internal ResponseScope Scope { get; } = scope;

        internal IEnumerable<IOperation> ArgumentsFor(IParameterSymbol parameter)
        {
            return Call.Arguments.Where(argument => Call.TargetMethod.MethodKind == MethodKind.DelegateInvoke
                ? argument.Parameter!.Ordinal == parameter.Ordinal
                : HttpSymbols.Same(argument.Parameter!.OriginalDefinition, parameter.OriginalDefinition))
                .Select(argument => argument.Value);
        }
    }
}
