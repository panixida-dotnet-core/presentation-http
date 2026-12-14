using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private IEnumerable<Payload> InvocationPayloads(IInvocationOperation call, ResultPath visited)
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

        if (method.MethodKind == MethodKind.DelegateInvoke && resolveHandlerValue?.Invoke(HttpOperations.DelegateReceiver(call)) is { } callback
            && (callback.FactoryReturns is not null
                || callback.Operation is IAnonymousFunctionOperation or IMethodReferenceOperation or IConditionalOperation or ISwitchExpressionOperation or ICoalesceOperation))
        {
            return CallbackPayloads(callback, visited.FollowInvocation(call));
        }

        return IsResultHelper(method) ? ReturnedValues(method, null, visited.FollowInvocation(call)) : TypedResultPayloads(call, visited);
    }

    private IEnumerable<Payload> SuccessPayloads(IOperation operation, ResultPath visited) =>
        CallbackPayloads(BindCallback(operation), visited);

    private HttpHandlerValue BindCallback(IOperation operation) =>
        resolveHandlerValue?.Invoke(operation) ?? new HttpHandlerValue(HttpOperations.ResolveLocalValue(operation, cancellationToken), []);

    private IEnumerable<Payload> CallbackPayloads(HttpHandlerValue callback, ResultPath visited)
    {
        if (callback.FactoryReturns is { } factory)
        {
            return factory().SelectMany(value => CallbackPayloads(value, visited));
        }

        if (callback.Resolve is not { } resolver)
        {
            return ReadCallback(callback.Operation, visited);
        }

        var active = activeCallbacks ?? [];
        if (active.Any(previous => previous.SameBinding(callback)))
        {
            return [];
        }

        var reader = new HttpResultPayloads(symbols, cancellationToken, reachableOnly, resolver, [.. active, callback]);
        return reader.ReadCallback(callback.Operation, visited.WithBindings(callback.Scope), scoped: true);
    }

    private IEnumerable<Payload> ReadCallback(IOperation? operation, ResultPath visited, bool scoped = false)
    {
        return operation switch
        {
            IAnonymousFunctionOperation callback => ReturnedValues(callback.Symbol, callback, visited, scopedCallback: scoped),
            IMethodReferenceOperation callback when IsResultFactory(callback.Method) => FactoryPayloads(callback.Method, null, visited),
            IMethodReferenceOperation callback => ReturnedValues(callback.Method, callback, visited, scopedCallback: scoped),
            IConditionalOperation choice => ConditionalCallbackPayloads(choice, visited),
            ISwitchExpressionOperation choice => PayloadArms(choice).SelectMany(arm => SuccessPayloads(arm.Value, visited)),
            ICoalesceOperation choice => HttpOperations.CoalesceOperands(choice, BindCallback(choice.Value).Operation)
                .SelectMany(operand => SuccessPayloads(operand, visited)),
            _ => []
        };
    }

    private IEnumerable<Payload> ConditionalCallbackPayloads(IConditionalOperation choice, ResultPath visited)
    {
        var condition = reachableOnly ? HttpOperations.BoundBoolean(choice.Condition, BoundPayloadOperand)
            : BoundPayloadOperand(choice.Condition).ConstantValue.Value as bool?;
        if (condition is { } selected)
        {
            return SuccessPayloads(selected ? choice.WhenTrue : choice.WhenFalse!, visited);
        }

        return SuccessPayloads(choice.WhenTrue, visited).Concat(SuccessPayloads(choice.WhenFalse!, visited));
    }
}
