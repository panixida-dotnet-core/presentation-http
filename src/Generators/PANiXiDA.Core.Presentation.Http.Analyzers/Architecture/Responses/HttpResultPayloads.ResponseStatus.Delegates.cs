using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool InspectResponseInvocation(ResponseInvocation invocation, List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        return invocation.Call is IInvocationOperation { TargetMethod.MethodKind: MethodKind.DelegateInvoke } call
            ? InspectResponseDelegate(HttpOperations.DelegateReceiver(call), invocation.Scope, invocation, inspected, inspect)
            : inspect(new ResponseScope(invocation.Method, invocation.Scope, invocation));
    }

    private bool InspectResponseDelegate(IOperation? operation, ResponseScope scope, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        var target = HttpOperations.ResolveLocalValue(operation, cancellationToken) ?? HttpOperations.Unwrap(operation);
        var combined = HttpOperations.CombinedDelegateOperands(target, scope, ResolveResponseArgument, cancellationToken);
        if (combined is not null)
        {
            return InspectCombinedResponseDelegate(combined, invocation, inspected, inspect);
        }

        return target switch
        {
            IAnonymousFunctionOperation callback => inspect(new ResponseScope(callback.Symbol, scope, invocation)),
            IMethodReferenceOperation callback => inspect(new ResponseScope(callback.Method, scope, invocation)),
            IParameterReferenceOperation parameter => InspectResponseParameter(parameter, scope, invocation, inspected, inspect),
            IConditionalOperation choice => InspectResponseChoice(choice, scope, invocation, inspected, inspect),
            ISwitchExpressionOperation selection => MatchResponseTargets(ResponseDelegateArms(selection, scope), invocation, arm =>
                InspectResponseDelegate(arm.Value, scope, invocation, inspected, inspect)),
            ICoalesceOperation coalesce => MatchResponseTargets(HttpOperations.CoalesceOperands(coalesce,
                ResponseArgumentOrigin(coalesce.Value, scope)), invocation,
                operand => InspectResponseDelegate(operand, scope, invocation, inspected, inspect)),
            ISimpleAssignmentOperation assignment => InspectResponseDelegate(assignment.Value, scope, invocation, inspected, inspect),
            IConversionOperation { OperatorMethod: null, Conversion.IsReference: true } conversion =>
                InspectResponseDelegate(conversion.Operand, scope, invocation, inspected, inspect),
            IInvocationOperation factory => InspectResponseFactory(new ResponseInvocation(factory, scope, readsReturnValue: true,
                matchesAnyTarget: invocation.MatchesAnyTarget),
                invocation, inspected, inspect),
            _ => false
        };
    }

    private IEnumerable<ISwitchExpressionArmOperation> ResponseDelegateArms(ISwitchExpressionOperation selection, ResponseScope scope) =>
        reachableOnly ? HttpOperations.ReachableSwitchArms(selection, operand => ResponseArgumentOrigin(operand, scope)) : selection.Arms;

    private bool InspectCombinedResponseDelegate((IOperation Operation, ResponseScope Scope)[] operands, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        if (invocation.ReadsReturnValue)
        {
            var last = HttpOperations.LastDelegateOperand(operands, ResolveResponseArgument, cancellationToken);
            return last >= 0 && InspectAwaitedResponseDelegates(operands, last, invocation, inspected, inspect);
        }

        if (!reachableOnly || invocation.MatchesAnyTarget)
        {
            return operands.Any(operand => InspectResponseDelegate(operand.Operation, operand.Scope, invocation, inspected, inspect));
        }

        var nonOkAfterCalls = ResponseStatusAfterDelegateTargets(operands, invocation, inspected, inspect);
        return nonOkAfterCalls && !MayRestoreOkAfterDelegates(operands, invocation, inspected);
    }

    private bool ResponseStatusAfterDelegateTargets((IOperation Operation, ResponseScope Scope)[] operands, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        var possible = invocation.WithAnyTarget();
        var capturesFaults = CapturesUnobservedFaults(invocation.Scope);
        var nonOk = false;
        for (var index = 0; index < operands.Length; index++)
        {
            var (operation, scope) = operands[index];
            nonOk = InspectResponseDelegate(operation, scope, invocation, inspected, inspect)
                || nonOk && !InspectResponseDelegate(operation, scope, possible, inspected, target => MayRestoreOk(target, inspected));
            if (!nonOk && capturesFaults && index + 1 < operands.Length
                && InspectResponseDelegate(operation, scope, possible, inspected, target => DelegateFaultEscapesResponse(target, invocation, inspected)))
            {
                return false;
            }
        }

        return nonOk;
    }

    private bool InspectAwaitedResponseDelegates((IOperation Operation, ResponseScope Scope)[] operands, int last,
        ResponseInvocation invocation, List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        var (operation, scope) = operands[last];
        var finalEffect = InspectResponseDelegate(operation, scope, invocation, inspected, inspect);
        if (invocation.Completion is null || finalEffect == invocation.MatchesAnyTarget)
        {
            return finalEffect;
        }

        return MayRestoreOkAfterDelegates(operands.Take(last), invocation, inspected) == invocation.MatchesAnyTarget;
    }

    private bool MayRestoreOkAfterDelegates(IEnumerable<(IOperation Operation, ResponseScope Scope)> operands, ResponseInvocation invocation,
        List<ResponseScope> inspected)
    {
        var deferred = invocation.ForDeferredEffects();
        return operands.Any(operand => InspectResponseDelegate(operand.Operation, operand.Scope, deferred, inspected,
            target => target.Method.IsAsync ? MayRestoreOk(target, inspected) : ForwardedCompletionWritesStatus(target, deferred, inspected)));
    }

    private bool InspectResponseChoice(IConditionalOperation choice, ResponseScope scope, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        var condition = reachableOnly ? HttpOperations.BoundBoolean(choice.Condition, operand => ResponseArgumentOrigin(operand, scope))
            : ResponseArgumentOrigin(choice.Condition, scope).ConstantValue.Value as bool?;
        if (condition is { } selected)
        {
            return InspectResponseDelegate(selected ? choice.WhenTrue : choice.WhenFalse, scope, invocation, inspected, inspect);
        }

        return MatchResponseTargets<IOperation?>([choice.WhenTrue, choice.WhenFalse], invocation,
            operand => InspectResponseDelegate(operand, scope, invocation, inspected, inspect));
    }

    private bool InspectResponseParameter(IParameterReferenceOperation parameter, ResponseScope scope, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        if (!HttpOperations.IsUnmodified(parameter, cancellationToken))
        {
            return false;
        }

        if (scope.FindInvocation((IMethodSymbol)parameter.Parameter.ContainingSymbol) is { } source)
        {
            return source.ArgumentsFor(parameter.Parameter, cancellationToken).Any(argument =>
                InspectResponseDelegate(argument, source.Scope, invocation, inspected, inspect));
        }

        return scope.Resolver?.Invoke(parameter) is { } binding
            && InspectResponseBinding(binding, parameter, scope, invocation, inspected, inspect);
    }

    private bool InspectResponseBinding(HttpHandlerValue binding, IOperation reference, ResponseScope scope, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        if (binding.FactoryReturns is { } factory)
        {
            return MatchResponseTargets(factory(), invocation, value => InspectResponseBinding(value, reference, scope, invocation, inspected, inspect));
        }

        return !HttpOperations.SameSyntax(binding.Operation, reference)
            && InspectResponseDelegate(binding.Operation, scope.WithBinding(binding), invocation, inspected, inspect);
    }

    private bool InspectResponseFactory(ResponseInvocation factory, ResponseInvocation invocation, List<ResponseScope> inspected,
        Func<ResponseScope, bool> inspect)
    {
        return InspectResponseInvocation(factory, inspected, scope => InspectResponseMethod(scope, inspected, declaration =>
            InspectFactoryReturns(declaration, scope, invocation, inspected, inspect)));
    }

    private static bool MatchResponseTargets<T>(IEnumerable<T> targets, ResponseInvocation invocation, Func<T, bool> inspect)
    {
        if (invocation.MatchesAnyTarget)
        {
            return targets.Any(inspect);
        }

        var candidates = targets.ToArray();
        return candidates.Length > 0 && candidates.All(inspect);
    }
}
