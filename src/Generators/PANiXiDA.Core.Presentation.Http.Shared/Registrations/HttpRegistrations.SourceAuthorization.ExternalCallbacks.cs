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
            var inputs = ExternalCallbackInputs(use).ToArray();
            foreach (var input in inputs.DefaultIfEmpty())
            {
                var invocation = new ExternalCallbackInvocation(use, input, inputs.Length == 0);
                foreach (var scope in BindExternalCallback(use.With(argument.Value), invocation).Targets)
                {
                    yield return scope;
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
        var parameter = argument.Parameter;
        var type = parameter?.OriginalDefinition.Type;
        return IsDelegateType(type) || type is ITypeParameterSymbol generic && AcceptsGenericCallback(generic, parameter!);
    }

    private static bool AcceptsGenericCallback(ITypeParameterSymbol type, IParameterSymbol parameter) =>
        type.ConstraintTypes.Any(IsDelegateType) || parameter.ContainingSymbol is IMethodSymbol { IsExtern: true } && IsDelegateType(parameter.Type);

    private static bool IsDelegateType(ITypeSymbol? type) => type is { TypeKind: TypeKind.Delegate }
        or { SpecialType: SpecialType.System_Delegate or SpecialType.System_MulticastDelegate };

    private ExternalCallbackBinding BindExternalCallback(ScopedOperation value, ExternalCallbackInvocation invocation)
    {
        var origin = ScopedOrigin(value);
        var operands = HttpOperations.CombinedDelegateOperands(origin.Operation, origin.Scope, MappingOperand, cancellationToken);
        if (operands is not null)
        {
            return CombinedExternalCallbacks(operands, invocation);
        }

        if (CallbackTarget(origin) is { } target)
        {
            if (IsActiveExternalCallback(invocation.Site, target.Method))
            {
                return new ExternalCallbackBinding([], static _ => false);
            }

            var scope = MappingCalls(target.Method, lambda: target.Lambda, lexicalParent: target.Owner, externalCallback: invocation);
            return new ExternalCallbackBinding([scope], path => AuthorizesLaterCallback(scope, path));
        }

        var alternatives = CallbackOperands(origin).Select(operand => BindExternalCallback(operand, invocation)).ToArray();
        return new ExternalCallbackBinding([.. alternatives.SelectMany(binding => binding.Targets)],
            path => alternatives.Length > 0 && alternatives.All(binding => binding.Authorizes(path)));
    }

    private ExternalCallbackBinding CombinedExternalCallbacks((IOperation Operation, MappingScope Scope)[] operands,
        ExternalCallbackInvocation invocation)
    {
        var parts = operands.Select(operand => BindExternalCallback(new ScopedOperation(operand.Scope, operand.Operation), invocation)).ToArray();
        var preceding = new List<Func<AuthorizationPath, bool>>();
        foreach (var part in parts)
        {
            foreach (var target in part.Targets)
            {
                target.PrecedingExternalCallbacks = [.. preceding, .. target.PrecedingExternalCallbacks];
            }

            preceding.Add(part.Authorizes);
        }

        return new ExternalCallbackBinding([.. parts.SelectMany(binding => binding.Targets)], path => parts.Any(binding => binding.Authorizes(path)));
    }

    private readonly struct ExternalCallbackBinding(MappingScope[] targets, Func<AuthorizationPath, bool> authorizes)
    {
        internal MappingScope[] Targets { get; } = targets;
        internal Func<AuthorizationPath, bool> Authorizes { get; } = authorizes;
    }

    private (IMethodSymbol Method, IAnonymousFunctionOperation? Lambda, MappingScope Owner)? CallbackTarget(ScopedOperation origin) =>
        origin.Operation switch
        {
            IAnonymousFunctionOperation lambda => (lambda.Symbol, lambda, origin.Scope),
            IMethodReferenceOperation reference when reference.Method.MethodKind == MethodKind.LocalFunction =>
                (reference.Method, null, DeclaringScope(origin.Scope, (IMethodSymbol)reference.Method.ContainingSymbol)),
            IMethodReferenceOperation reference when reference.Method.MethodKind == MethodKind.Ordinary
                && CanInspectHelper(reference.Method, invokedAsDelegate: true) => (reference.Method, null, origin.Scope),
            _ => null
        };

    private ScopedOperation[] CallbackOperands(ScopedOperation origin) => origin.Operation switch
    {
        ISimpleAssignmentOperation assignment => [origin.With(assignment.Value)],
        IConditionalOperation conditional => ConditionalValues(origin, conditional),
        ISwitchExpressionOperation selection => SwitchValues(origin, selection),
        ICoalesceOperation coalesce => CoalescedValues(origin, coalesce),
        IInvocationOperation => [.. FactoryValues(origin)],
        _ => []
    };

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
