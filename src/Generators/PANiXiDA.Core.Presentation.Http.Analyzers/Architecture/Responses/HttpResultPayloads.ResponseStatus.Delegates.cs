using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool InspectResponseInvocation(ResponseInvocation invocation, List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        var call = invocation.Call;
        return call.TargetMethod.MethodKind == MethodKind.DelegateInvoke
            ? InspectResponseDelegate(HttpOperations.DelegateReceiver(call), invocation.Scope, invocation, inspected, inspect)
            : inspect(new ResponseScope(call.TargetMethod, invocation.Scope, invocation));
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

        var possible = invocation.WithAnyTarget();
        var nonOkAfterCalls = operands.Aggregate(false, (nonOk, operand) => InspectResponseDelegate(operand.Operation, operand.Scope, invocation, inspected, inspect)
            || nonOk && !InspectResponseDelegate(operand.Operation, operand.Scope, possible, inspected,
                target => MayRestoreOk(target, inspected)));
        return nonOkAfterCalls && !MayRestoreOkAfterDelegates(operands, invocation, inspected);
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
        if (ResponseArgumentOrigin(choice.Condition, scope).ConstantValue is { HasValue: true, Value: bool selected })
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
            return source.ArgumentsFor(parameter.Parameter).Any(argument =>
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
            MatchResponseTargets(ReturnedResponseValues(declaration), invocation,
                value => InspectResponseDelegate(value, scope, invocation, inspected, inspect))));
    }

    private IEnumerable<IOperation> ReturnedResponseValues(SyntaxNode declaration)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var body = model.GetOperation(declaration, cancellationToken) switch
        {
            IAnonymousFunctionOperation callback => callback.Body,
            ILocalFunctionOperation local => local.Body,
            var operation => operation
        };
        return HttpOperations.ReturnValues(body, symbols.Compilation).OfType<IOperation>()
            .Where(value => HttpOperations.Unwrap(value) is not IThrowOperation);
    }

    private static bool MatchResponseTargets<T>(IEnumerable<T> targets, ResponseInvocation invocation, Func<T, bool> inspect) =>
        invocation.MatchesAnyTarget ? targets.Any(inspect) : targets.All(inspect);
}
