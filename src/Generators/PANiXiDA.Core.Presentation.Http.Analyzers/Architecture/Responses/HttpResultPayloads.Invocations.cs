using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private IEnumerable<Payload> InvocationPayloads(IInvocationOperation call, IReadOnlyList<IMethodSymbol> visited)
    {
        var method = call.TargetMethod;
        if (method.Name == nameof(Task.FromResult)
            && (HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.Task))
                || HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTask))))
        {
            return ReadPayloads(HttpOperations.Argument(call, ResultArgument)!.Value, visited);
        }

        if (IsResultFactory(method))
        {
            return FactoryPayloads(method, call, visited);
        }

        if (method.Name == ToHttpResult && HttpOperations.IsDeclaredBy(call, symbols.ResultMapper))
        {
            return SuccessPayloads(HttpOperations.Argument(call, SuccessCallbackArgument)!.Value, visited);
        }

        if (method.MethodKind == MethodKind.DelegateInvoke && resolveHandlerValue?.Invoke(call.Instance!) is { } callback
            && callback is IAnonymousFunctionOperation or IMethodReferenceOperation or IConditionalOperation or ISwitchExpressionOperation)
        {
            return CallbackPayloads(callback, visited);
        }

        return IsResultHelper(method) ? ReturnedValues(method, null, visited) : TypedResultPayloads(call, visited);
    }

    private IEnumerable<Payload> SuccessPayloads(IOperation operation, IReadOnlyList<IMethodSymbol> visited) =>
        CallbackPayloads(resolveHandlerValue?.Invoke(operation) ?? HttpOperations.ResolveLocalValue(operation, cancellationToken), visited);

    private IEnumerable<Payload> CallbackPayloads(IOperation? operation, IReadOnlyList<IMethodSymbol> visited)
    {
        return operation switch
        {
            IAnonymousFunctionOperation callback => ReturnedValues(callback.Symbol, callback, visited),
            IMethodReferenceOperation callback when IsResultFactory(callback.Method) => FactoryPayloads(callback.Method, null, visited),
            IMethodReferenceOperation callback => ReturnedValues(callback.Method, callback, visited),
            IConditionalOperation choice => ConditionalCallbackPayloads(choice, visited),
            ISwitchExpressionOperation choice => choice.Arms.SelectMany(arm => SuccessPayloads(arm.Value, visited)),
            _ => []
        };
    }

    private IEnumerable<Payload> ConditionalCallbackPayloads(IConditionalOperation choice, IReadOnlyList<IMethodSymbol> visited)
    {
        if (choice.Condition.ConstantValue is { HasValue: true, Value: bool selected })
        {
            return SuccessPayloads(selected ? choice.WhenTrue : choice.WhenFalse!, visited);
        }

        return SuccessPayloads(choice.WhenTrue, visited).Concat(SuccessPayloads(choice.WhenFalse!, visited));
    }
}
