using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private sealed class ResponseScope(IMethodSymbol method, ResponseScope? lexicalParent = null, ResponseInvocation? invocation = null,
        Func<IOperation, HttpHandlerValue>? resolver = null)
    {
        internal IMethodSymbol Method { get; } = method;
        internal Func<IOperation, HttpHandlerValue>? Resolver { get; } = resolver ?? lexicalParent?.Resolver;

        internal ResponseScope WithResolver(Func<IOperation, HttpHandlerValue>? binding) => new(Method, lexicalParent, invocation, binding);

        internal ResponseInvocation? FindInvocation(IMethodSymbol owner)
        {
            return HttpSymbols.Same(HttpSymbols.MethodDefinition(Method), HttpSymbols.MethodDefinition(owner))
                ? invocation : lexicalParent?.FindInvocation(owner);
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
