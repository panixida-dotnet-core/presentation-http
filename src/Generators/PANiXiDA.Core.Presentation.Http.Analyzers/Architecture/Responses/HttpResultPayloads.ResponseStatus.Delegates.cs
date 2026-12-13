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
        var combined = HttpOperations.CombinedDelegateOperands(target, operand => ResponseArgumentOrigin(operand, scope), cancellationToken);
        if (combined is not null)
        {
            return InspectCombinedResponseDelegate(combined, scope, invocation, inspected, inspect);
        }

        return target switch
        {
            IAnonymousFunctionOperation callback => inspect(new ResponseScope(callback.Symbol, scope, invocation)),
            IMethodReferenceOperation callback => inspect(new ResponseScope(callback.Method, scope, invocation)),
            IParameterReferenceOperation parameter => InspectResponseParameter(parameter, scope, invocation, inspected, inspect),
            IConditionalOperation choice => InspectResponseChoice(choice, scope, invocation, inspected, inspect),
            ISwitchExpressionOperation selection => selection.Arms.All(arm =>
                InspectResponseDelegate(arm.Value, scope, invocation, inspected, inspect)),
            ICoalesceOperation coalesce => HttpOperations.CoalesceOperands(coalesce,
                ResponseArgumentOrigin(coalesce.Value, scope))
                .All(operand => InspectResponseDelegate(operand, scope, invocation, inspected, inspect)),
            IConversionOperation { OperatorMethod: null, Conversion.IsReference: true } conversion =>
                InspectResponseDelegate(conversion.Operand, scope, invocation, inspected, inspect),
            IInvocationOperation factory => InspectResponseFactory(new ResponseInvocation(factory, scope, readsReturnValue: true),
                invocation, inspected, inspect),
            _ => false
        };
    }

    private bool InspectCombinedResponseDelegate(IOperation[] operands, ResponseScope scope, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        if (invocation.ReadsReturnValue)
        {
            var last = HttpOperations.LastDelegateOperand(operands, operand => HttpOperations.IsDefinitelyNull(operand, scope, ResolveResponseArgument, cancellationToken));
            return InspectResponseDelegate(operands.ElementAtOrDefault(last), scope, invocation, inspected, inspect);
        }

        return operands.Any(operand => InspectResponseDelegate(operand, scope, invocation, inspected, inspect));
    }

    private bool InspectResponseChoice(IConditionalOperation choice, ResponseScope scope, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        if (choice.Condition.ConstantValue is { HasValue: true, Value: bool selected })
        {
            return InspectResponseDelegate(selected ? choice.WhenTrue : choice.WhenFalse, scope, invocation, inspected, inspect);
        }

        return InspectResponseDelegate(choice.WhenTrue, scope, invocation, inspected, inspect)
            && InspectResponseDelegate(choice.WhenFalse, scope, invocation, inspected, inspect);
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
            return factory().All(value => InspectResponseBinding(value, reference, scope, invocation, inspected, inspect));
        }

        return !HttpOperations.SameSyntax(binding.Operation, reference)
            && InspectResponseDelegate(binding.Operation, scope.WithBinding(binding), invocation, inspected, inspect);
    }

    private bool InspectResponseFactory(ResponseInvocation factory, ResponseInvocation invocation, List<ResponseScope> inspected,
        Func<ResponseScope, bool> inspect)
    {
        return InspectResponseInvocation(factory, inspected, scope => InspectResponseMethod(scope, inspected, declaration =>
        {
            var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
            var body = model.GetOperation(declaration, cancellationToken) switch
            {
                IAnonymousFunctionOperation callback => callback.Body,
                ILocalFunctionOperation local => local.Body,
                var operation => operation
            };
            return HttpOperations.ReturnValues(body, symbols.Compilation).OfType<IOperation>()
                .Where(value => HttpOperations.Unwrap(value) is not IThrowOperation)
                .All(value => InspectResponseDelegate(value, scope, invocation, inspected, inspect));
        }));
    }
}
