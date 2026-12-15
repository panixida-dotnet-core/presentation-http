using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Pagination;

internal sealed class HttpMappedHandlers(Compilation compilation, CancellationToken cancellationToken)
{
    internal IEnumerable<Handler?> Resolve(HttpHandlerValue argument) => Resolve(argument, []);

    private IEnumerable<Handler?> Resolve(HttpHandlerValue argument, IReadOnlyList<IMethodSymbol> factories)
    {
        if (argument.FactoryReturns is { } mappedFactory)
        {
            return mappedFactory().SelectMany(value => Resolve(value, factories));
        }

        if (HttpOperations.Unwrap(argument.Operation) is ILocalReferenceOperation local
            && HttpOperations.CombinedDelegateOperands(local, argument, DelegateOperand, cancellationToken) is { Length: 1 } operands)
        {
            var (target, binding) = operands[0];
            return ResolveOperand(binding, target, factories);
        }

        return HttpOperations.ResolveLocalValue(argument.Operation, cancellationToken) switch
        {
            IMethodReferenceOperation method => [new Handler(method.Method, argument.WithOperation(method))],
            IAnonymousFunctionOperation lambda => [new Handler(lambda.Symbol, argument.WithOperation(lambda))],
            IConditionalOperation conditional => ConditionalHandlers(argument, conditional, factories),
            ISwitchExpressionOperation selection => HttpOperations.ReachableSwitchArms(selection, operation => BoundOperand(argument, operation))
                .SelectMany(arm => ResolveOperand(argument, arm.Value, factories)),
            ICoalesceOperation coalesce => CoalescingHandlers(argument, coalesce, factories),
            IConversionOperation { OperatorMethod: null, Conversion.IsReference: true } conversion => ResolveOperand(argument, conversion.Operand, factories),
            IInvocationOperation call when CanInspectFactory(call.TargetMethod, factories) => FactoryHandlers(argument, call.TargetMethod, factories),
            IThrowOperation => [],
            _ => [null]
        };
    }

    private static (IOperation Operation, HttpHandlerValue Scope) DelegateOperand(IOperation operation, HttpHandlerValue argument)
    {
        if (argument.Resolve is not { } resolve)
        {
            return (HttpOperations.Unwrap(operation)!, argument);
        }

        var value = resolve(operation);
        return (value.Operation!, value);
    }

    private IEnumerable<Handler?> CoalescingHandlers(HttpHandlerValue argument, ICoalesceOperation coalesce, IReadOnlyList<IMethodSymbol> factories)
    {
        var left = argument.Resolve?.Invoke(coalesce.Value).Operation ?? HttpOperations.ResolveLocalValue(coalesce.Value, cancellationToken);
        return HttpOperations.CoalesceOperands(coalesce, left).SelectMany(operand => ResolveOperand(argument, operand, factories));
    }

    private IEnumerable<Handler?> ConditionalHandlers(HttpHandlerValue argument, IConditionalOperation condition, IReadOnlyList<IMethodSymbol> factories)
    {
        if (HttpOperations.BoundBoolean(condition.Condition, operation => BoundOperand(argument, operation)) is { } value)
        {
            return ResolveOperand(argument, value ? condition.WhenTrue : condition.WhenFalse!, factories);
        }

        return ResolveOperand(argument, condition.WhenTrue, factories).Concat(ResolveOperand(argument, condition.WhenFalse!, factories));
    }

    private static IOperation BoundOperand(HttpHandlerValue argument, IOperation operation) =>
        argument.Resolve?.Invoke(operation).Operation ?? operation;

    private IEnumerable<Handler?> ResolveOperand(HttpHandlerValue argument, IOperation operand, IReadOnlyList<IMethodSymbol> factories) =>
        Resolve(argument.Resolve?.Invoke(operand) ?? argument.WithOperation(operand), factories);

    private IEnumerable<Handler?> FactoryHandlers(HttpHandlerValue argument, IMethodSymbol method, IReadOnlyList<IMethodSymbol> factories)
    {
        IMethodSymbol[] path = [.. factories, method];
        return HttpOperations.MethodBodies(method, compilation, cancellationToken)
            .SelectMany(body => HttpOperations.ReturnValues(body, compilation)).OfType<IOperation>()
            .SelectMany(value => ResolveOperand(argument, value, path));
    }

    private bool CanInspectFactory(IMethodSymbol method, IReadOnlyList<IMethodSymbol> factories)
    {
        return method.ReturnType is INamedTypeSymbol { TypeKind: TypeKind.Delegate }
            && !method.IsGenericMethod && !method.ContainingType.IsGenericType && !HttpSymbols.MethodImplementation(method).IsExtern
            && HttpOperations.CanInspectImplementation(method, compilation) && !factories.Any(previous => HttpSymbols.Same(previous, method));
    }

    internal sealed class Handler(IMethodSymbol method, HttpHandlerValue value)
    {
        internal IMethodSymbol Method { get; } = method;
        internal HttpHandlerValue Value { get; } = value;
        internal IOperation? Expression => Value.Operation;
    }
}
