using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<MappingScope> ExternalCallbackScopes(MappingScope caller)
    {
        foreach (var argument in ExternalCallbackArguments(caller).Where(AcceptsCallback))
        {
            var use = new ScopedOperation(caller, argument);
            foreach (var (method, lambda, owner) in CallbackTargets(use.With(argument.Value)).Distinct())
            {
                if (!IsActiveExternalCallback(use, method))
                {
                    foreach (var input in ExternalCallbackInputs(use))
                    {
                        var invocation = new ExternalCallbackInvocation(use, input);
                        yield return MappingCalls(method, lambda: lambda, lexicalParent: owner, externalCallback: invocation);
                    }
                }
            }
        }
    }

    private IEnumerable<IArgumentOperation> ExternalCallbackArguments(MappingScope caller)
    {
        var calls = caller.Calls.Where(IsOpaqueCallbackInvocation).SelectMany(site => ((IInvocationOperation)site.Operation).Arguments);
        var creations = MappingBodies(caller).SelectMany(body => HttpOperations.BoundObjectCreations(body, operand => BoundMappingOperand(caller, operand)))
            .SelectMany(creation => creation.Arguments);
        return calls.Concat(creations);
    }

    private static bool IsOpaqueCallbackInvocation(ScopedOperation site)
    {
        var method = ((IInvocationOperation)site.Operation).TargetMethod;
        return !HttpOperations.IsFrameworkDelegateComposition(method)
            && (method.IsExtern || !site.Scope.Helpers.ContainsKey(site.Syntax.Span));
    }

    private static bool AcceptsCallback(IArgumentOperation argument)
    {
        var type = argument.Parameter?.OriginalDefinition.Type;
        return IsDelegateType(type) || type is ITypeParameterSymbol parameter && parameter.ConstraintTypes.Any(IsDelegateType);
    }

    private static bool IsDelegateType(ITypeSymbol? type) => type is { TypeKind: TypeKind.Delegate }
        or { SpecialType: SpecialType.System_Delegate or SpecialType.System_MulticastDelegate };

    private IEnumerable<(IMethodSymbol Method, IAnonymousFunctionOperation? Lambda, MappingScope Owner)> CallbackTargets(ScopedOperation value)
    {
        var origin = ScopedOrigin(value);
        return origin.Operation switch
        {
            IAnonymousFunctionOperation lambda => [(lambda.Symbol, lambda, origin.Scope)],
            IMethodReferenceOperation reference when reference.Method.MethodKind == MethodKind.LocalFunction =>
                [(reference.Method, null, DeclaringScope(origin.Scope, (IMethodSymbol)reference.Method.ContainingSymbol))],
            IMethodReferenceOperation reference when reference.Method.MethodKind == MethodKind.Ordinary
                && CanInspectHelper(reference.Method, invokedAsDelegate: true) => [(reference.Method, null, origin.Scope)],
            _ => CallbackOperands(origin).SelectMany(CallbackTargets)
        };
    }

    private IEnumerable<ScopedOperation> CallbackOperands(ScopedOperation origin)
    {
        if (HttpOperations.CombinedDelegateOperands(origin.Operation, origin.Scope, MappingOperand, cancellationToken) is { } operands)
        {
            return operands.Select(operand => new ScopedOperation(operand.Scope, operand.Operation));
        }

        return origin.Operation switch
        {
            ISimpleAssignmentOperation assignment => [origin.With(assignment.Value)],
            IConditionalOperation conditional => ConditionalValues(origin, conditional),
            ISwitchExpressionOperation selection => SwitchValues(origin, selection),
            ICoalesceOperation coalesce => CoalescedValues(origin, coalesce),
            IInvocationOperation => FactoryValues(origin),
            _ => []
        };
    }

    private static bool IsActiveExternalCallback(ScopedOperation use, IMethodSymbol method)
    {
        var definition = HttpSymbols.MethodDefinition(method);
        for (var scope = use.Scope; scope is not null; scope = scope.Caller ?? scope.ExternalCallback?.Site.Scope)
        {
            if (scope.ExternalCallback is { } previous && HttpOperations.SameSyntax(previous.Site.Operation, use.Operation)
                && HttpSymbols.Same(HttpSymbols.MethodDefinition(scope.Method), definition))
            {
                return true;
            }
        }

        return false;
    }
}
