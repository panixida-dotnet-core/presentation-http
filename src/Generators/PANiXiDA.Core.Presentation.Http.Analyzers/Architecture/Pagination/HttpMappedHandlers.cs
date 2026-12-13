using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Pagination;

internal sealed class HttpMappedHandlers(Compilation compilation, CancellationToken cancellationToken)
{
    internal IEnumerable<Handler> Resolve(IOperation argument)
    {
        return Resolve(argument, []);
    }

    private IEnumerable<Handler> Resolve(IOperation argument, IReadOnlyList<IMethodSymbol> factories)
    {
        var value = HttpOperations.ResolveLocalValue(argument, cancellationToken);
        return value switch
        {
            IMethodReferenceOperation method => [new Handler(method.Method, method)],
            IAnonymousFunctionOperation lambda => [new Handler(lambda.Symbol, lambda)],
            IConditionalOperation conditional => ConditionalHandlers(conditional, factories),
            ISwitchExpressionOperation selection => selection.Arms.SelectMany(arm => Resolve(arm.Value, factories)),
            IInvocationOperation call when CanInspectFactory(call.TargetMethod, factories) => FactoryHandlers(call.TargetMethod, factories),
            _ => HttpOperations.Unwrap(argument)!.Type is INamedTypeSymbol { DelegateInvokeMethod: { } signature }
                ? [new Handler(signature, null)] : []
        };
    }

    private IEnumerable<Handler> ConditionalHandlers(IConditionalOperation condition, IReadOnlyList<IMethodSymbol> factories)
    {
        if (condition.Condition.ConstantValue is { HasValue: true, Value: bool value })
        {
            return Resolve(value ? condition.WhenTrue : condition.WhenFalse!, factories);
        }

        return Resolve(condition.WhenTrue, factories).Concat(Resolve(condition.WhenFalse!, factories));
    }

    private IEnumerable<Handler> FactoryHandlers(IMethodSymbol method, IReadOnlyList<IMethodSymbol> factories)
    {
        IMethodSymbol[] path = [.. factories, method];
        return HttpOperations.MethodBodies(method, compilation, cancellationToken)
            .SelectMany(body => HttpOperations.ReturnValues(body, compilation)).OfType<IOperation>().SelectMany(value => Resolve(value, path));
    }

    private bool CanInspectFactory(IMethodSymbol method, IReadOnlyList<IMethodSymbol> factories)
    {
        return method.ReturnType is INamedTypeSymbol { TypeKind: TypeKind.Delegate }
            && !method.IsGenericMethod && !method.ContainingType.IsGenericType
            && HttpOperations.CanInspectImplementation(method, compilation) && !factories.Any(previous => HttpSymbols.Same(previous, method));
    }

    internal sealed class Handler(IMethodSymbol method, IOperation? expression)
    {
        internal IMethodSymbol Method { get; } = method;
        internal IOperation? Expression { get; } = expression;
    }
}
