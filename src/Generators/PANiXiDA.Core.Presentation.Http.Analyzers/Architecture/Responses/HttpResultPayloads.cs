using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads(HttpSymbols httpSymbols, CancellationToken token, bool reachableOnly = false,
    Func<IOperation, HttpHandlerValue>? resolveHandlerValue = null, IReadOnlyList<HttpHandlerValue>? activeCallbacks = null)
{
    private const string ResultArgument = "result";
    private const string TaskArgument = "task";
    private const string ToHttpResult = "ToHttpResult";
    private const string SuccessCallbackArgument = "onSuccess";

    private readonly HttpSymbols symbols = httpSymbols;
    private readonly CancellationToken cancellationToken = token;
    private readonly INamedTypeSymbol? valueResult =
        httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.ValueHttpResult);
    private readonly INamedTypeSymbol? httpResult = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.HttpResult);
    private readonly INamedTypeSymbol? typedOk = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.TypedOk);
    private readonly INamedTypeSymbol? typedOkOfValue = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.TypedOkOfValue);
    private readonly INamedTypeSymbol? emptyResult = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.EmptyHttpResult);
    private readonly INamedTypeSymbol? httpContext = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.HttpContext);
    private readonly INamedTypeSymbol? defaultHttpContext = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.DefaultHttpContext);
    private readonly INamedTypeSymbol? httpResponse = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.HttpResponse);
    private readonly INamedTypeSymbol? responseExtensions = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.ResponseExtensions);
    private readonly INamedTypeSymbol? task = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.TaskOfValue);
    private readonly INamedTypeSymbol? valueTask = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTaskOfValue);

    internal IEnumerable<Payload> ForHandler(IMethodSymbol method, IOperation? handler, IReadOnlyList<IMethodSymbol>? scope = null)
    {
        return ReturnedValues(method, handler, new ResultPath(scope ?? [], []));
    }

    private ITypeSymbol BindType(ITypeSymbol type, ResultPath path) => HttpTypeArguments.Bind(type, symbols.Compilation, path.Bindings);

    private IEnumerable<Payload> ReturnedValues(IMethodSymbol method, IOperation? handler, ResultPath visited,
        bool scopedCallback = false)
    {
        var definition = HttpSymbols.MethodDefinition(method);
        if (!scopedCallback && visited.Execution.Any(previous => HttpSymbols.Same(HttpSymbols.MethodDefinition(previous.Method), definition)))
        {
            return [];
        }

        var path = visited.Enter(method);
        if (handler is IAnonymousFunctionOperation lambda)
        {
            return Returns(lambda.Body, path);
        }

        if (!HttpOperations.CanInspectImplementation(method, symbols.Compilation))
        {
            return PayloadsFromType(BindType(method.ReturnType, path));
        }

        return HttpOperations.MethodBodies(method, symbols.Compilation, cancellationToken).SelectMany(body => Returns(body, path));
    }

    private IEnumerable<Payload> Returns(IOperation? operation, ResultPath visited)
    {
        return HttpOperations.ReturnValues(operation, reachableOnly ? symbols.Compilation : null)
            .SelectMany(value => ReadPayloads(value, visited.AtReturn(value?.Syntax)));
    }

    private IEnumerable<Payload> ReadPayloads(IOperation? operation, ResultPath visited)
    {
        return HttpOperations.Unwrap(operation) switch
        {
            IConversionOperation { Conversion: { IsReference: true, IsImplicit: true } } conversion =>
                ReadPayloads(conversion.Operand, visited),
            IConversionOperation conversion when conversion.Type is INamedTypeSymbol union && IsResultUnion(union) =>
                ReadPayloads(conversion.Operand, visited),
            IObjectCreationOperation creation => HttpSymbols.Same(creation.Type!.OriginalDefinition, valueTask)
                ? ValueTaskPayloads(creation, visited) : TypedResultPayloads(creation, visited),
            IInvocationOperation call => InvocationPayloads(call, visited),
            IConditionalOperation conditional => ConditionalPayloads(conditional, visited),
            ICoalesceOperation coalesce => ReadPayloads(coalesce.Value, visited)
                .Concat(ReadPayloads(coalesce.WhenNull, visited)),
            ISwitchExpressionOperation choice => choice.Arms.SelectMany(arm => ReadPayloads(arm.Value, visited)),
            IAwaitOperation awaited => ReadPayloads(AwaitedValue(awaited.Operation), visited),
            ILocalReferenceOperation local when HttpOperations.LocalValue(local, cancellationToken) is { } initializer =>
                ReadPayloads(initializer, visited),
            var result => TypedResultPayloads(result, visited)
        };
    }

    private IEnumerable<Payload> ConditionalPayloads(IConditionalOperation conditional, ResultPath visited)
    {
        if (reachableOnly && PayloadCondition(conditional).ConstantValue is { HasValue: true, Value: bool condition })
        {
            return ReadPayloads(condition ? conditional.WhenTrue : conditional.WhenFalse, visited);
        }

        return ReadPayloads(conditional.WhenTrue, visited).Concat(ReadPayloads(conditional.WhenFalse, visited));
    }

    private IOperation PayloadCondition(IConditionalOperation conditional) =>
        resolveHandlerValue?.Invoke(conditional.Condition).Operation ?? conditional.Condition;

    private IEnumerable<Payload> ValueTaskPayloads(IObjectCreationOperation creation, ResultPath visited)
    {
        if (creation.Arguments.FirstOrDefault(argument => argument.Parameter!.Name is ResultArgument or TaskArgument) is { } wrapped)
        {
            return ReadPayloads(wrapped.Value, visited);
        }

        return creation.Arguments.IsEmpty ? [] : TypedResultPayloads(creation, visited);
    }

    private readonly struct ResultFrame(IMethodSymbol method, SyntaxNode? returnSite, bool followedFromCaller)
    {
        internal IMethodSymbol Method { get; } = method;
        internal SyntaxNode? ReturnSite { get; } = returnSite;
        internal bool FollowedFromCaller { get; } = followedFromCaller;

        internal ResultFrame AtReturn(SyntaxNode? site) => new(Method, site, FollowedFromCaller);
    }

    private readonly struct ResultPath(IReadOnlyList<IMethodSymbol> bindings, IReadOnlyList<ResultFrame> execution, bool followNextFrame = false)
    {
        internal IReadOnlyList<IMethodSymbol> Bindings { get; } = bindings;
        internal IReadOnlyList<ResultFrame> Execution { get; } = execution;

        internal ResultPath Enter(IMethodSymbol method) => new([.. Bindings, method], [.. Execution, new(method, null, followNextFrame)]);

        internal ResultPath WithBindings(IReadOnlyList<IMethodSymbol> scope) => new([.. Bindings, .. scope], Execution, followNextFrame);

        internal ResultPath FollowInvocation() => new(Bindings, Execution, followNextFrame: true);

        internal ResultPath AtReturn(SyntaxNode? site) => new(Bindings,
            [.. Execution.Take(Execution.Count - 1), Execution[Execution.Count - 1].AtReturn(site)], followNextFrame);
    }

    internal readonly struct Payload(ITypeSymbol? type, bool isHttpOk, bool isTypedOk)
    {
        internal ITypeSymbol? Type { get; } = type;
        internal bool IsHttpOk { get; } = isHttpOk;
        internal bool IsTypedOk { get; } = isTypedOk;
    }
}
