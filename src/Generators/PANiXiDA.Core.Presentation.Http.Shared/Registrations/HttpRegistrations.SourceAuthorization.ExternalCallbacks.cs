using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<ScopedOperation> ExternalCallbackUses(MappingScope owner, IMethodSymbol method) =>
        owner.AllCalls().Where(IsOpaqueCallbackInvocation)
            .SelectMany(site => ((IInvocationOperation)site.Operation).Arguments.Select(site.With))
            .Where(argument => PassesCallback(argument.With(((IArgumentOperation)argument.Operation).Value), owner, method));

    private static bool IsOpaqueCallbackInvocation(ScopedOperation site) =>
        !site.Scope.Helpers.ContainsKey(site.Syntax.Span)
        && !HttpOperations.IsFrameworkDelegateComposition(((IInvocationOperation)site.Operation).TargetMethod);

    private bool PassesCallback(ScopedOperation value, MappingScope owner, IMethodSymbol method)
    {
        var origin = ScopedOrigin(value);
        if (HttpOperations.CombinedDelegateOperands(origin.Operation, origin.Scope, MappingOperand, cancellationToken) is { } operands)
        {
            return operands.Any(operand => PassesCallback(new ScopedOperation(operand.Scope, operand.Operation), owner, method));
        }

        return origin.Scope == owner && origin.Operation switch
        {
            IAnonymousFunctionOperation lambda => HttpSymbols.Same(HttpSymbols.MethodDefinition(lambda.Symbol), method),
            IMethodReferenceOperation reference => HttpSymbols.Same(HttpSymbols.MethodDefinition(reference.Method), method),
            _ => false
        };
    }
}
