using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal sealed class HttpResultPayloads(HttpSymbols symbols, CancellationToken cancellationToken)
{
    private readonly INamedTypeSymbol? valueResult =
        symbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.IValueHttpResult`1");
    private readonly INamedTypeSymbol? httpResult = symbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.IResult");
    private readonly INamedTypeSymbol? typedOk = symbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.HttpResults.Ok");
    private readonly INamedTypeSymbol? typedOkOfValue = symbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.HttpResults.Ok`1");
    private readonly INamedTypeSymbol? task = symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
    private readonly INamedTypeSymbol? valueTask = symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");

    internal IEnumerable<Payload> ForHandler(IMethodSymbol method, IOperation? handler)
    {
        return ReturnedValues(method, handler, []);
    }

    private IEnumerable<Payload> ReturnedValues(IMethodSymbol method, IOperation? handler, IReadOnlyList<IMethodSymbol> visited)
    {
        if (visited.Any(previous => HttpSymbols.Same(previous.OriginalDefinition, method.OriginalDefinition)))
        {
            return [];
        }

        IMethodSymbol[] path = [.. visited, method];
        if (handler is IAnonymousFunctionOperation lambda)
        {
            return Returns(lambda.Body, path);
        }

        return method.DeclaringSyntaxReferences.SelectMany(reference =>
        {
            var declaration = reference.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
            return model.GetOperation(declaration, cancellationToken) switch
            {
                IMethodBodyOperation body => Returns(body, path),
                ILocalFunctionOperation local => Returns(local.Body, path),
                _ => []
            };
        });
    }

    private IEnumerable<Payload> Returns(IOperation? operation, IReadOnlyList<IMethodSymbol> visited)
    {
        return operation switch
        {
            null or IAnonymousFunctionOperation or ILocalFunctionOperation => [],
            IReturnOperation result => ReadPayloads(result.ReturnedValue, visited),
            _ => operation.ChildOperations.SelectMany(child => Returns(child, visited))
        };
    }

    private IEnumerable<Payload> ReadPayloads(IOperation? operation, IReadOnlyList<IMethodSymbol> visited)
    {
        return HttpOperations.Unwrap(operation) switch
        {
            IConversionOperation { Conversion: { IsReference: true, IsImplicit: true } } conversion =>
                ReadPayloads(conversion.Operand, visited),
            IConversionOperation conversion when conversion.Type is INamedTypeSymbol union && IsResultUnion(union) =>
                ReadPayloads(conversion.Operand, visited),
            IInvocationOperation call when call.TargetMethod.Name == "FromResult"
                && (HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task"))
                    || HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask"))) =>
                ReadPayloads(HttpOperations.Argument(call, "result")?.Value, visited),
            IObjectCreationOperation creation when HttpSymbols.Same(creation.Type?.OriginalDefinition, valueTask) =>
                ValueTaskPayloads(creation, visited),
            IInvocationOperation call when IsResultFactory(call.TargetMethod) =>
                FactoryPayloads(call.TargetMethod, call, visited),
            IInvocationOperation call when call.TargetMethod.Name == "ToHttpResult" && HttpOperations.IsDeclaredBy(call, symbols.ResultMapper) =>
                HttpOperations.ResolveLocalValue(HttpOperations.Argument(call, "onSuccess")?.Value, cancellationToken) switch
                {
                    IAnonymousFunctionOperation callback => Returns(callback.Body, visited),
                    IMethodReferenceOperation callback when IsResultFactory(callback.Method) => FactoryPayloads(callback.Method, null, visited),
                    IMethodReferenceOperation callback => ReturnedValues(callback.Method, callback, visited),
                    _ => []
                },
            IInvocationOperation call when IsResultHelper(call.TargetMethod) => ReturnedValues(call.TargetMethod, null, visited),
            IConditionalOperation conditional => ReadPayloads(conditional.WhenTrue, visited)
                .Concat(ReadPayloads(conditional.WhenFalse, visited)),
            ICoalesceOperation coalesce => ReadPayloads(coalesce.Value, visited)
                .Concat(ReadPayloads(coalesce.WhenNull, visited)),
            ISwitchExpressionOperation choice => choice.Arms.SelectMany(arm => ReadPayloads(arm.Value, visited)),
            IAwaitOperation awaited => ReadPayloads(AwaitedValue(awaited.Operation), visited),
            ILocalReferenceOperation local when HttpOperations.LocalValue(local, cancellationToken) is { } initializer =>
                ReadPayloads(initializer, visited),
            var result => TypedResultPayloads(result, visited)
        };
    }

    private IEnumerable<Payload> ValueTaskPayloads(IObjectCreationOperation creation, IReadOnlyList<IMethodSymbol> visited)
    {
        if (creation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name is "result" or "task") is { } wrapped)
        {
            return ReadPayloads(wrapped.Value, visited);
        }

        return creation.Arguments.IsEmpty ? [] : TypedResultPayloads(creation, visited);
    }

    private IEnumerable<Payload> TypedResultPayloads(IOperation? result, IReadOnlyList<IMethodSymbol> path)
    {
        if (result?.Type is not { } type || result.ConstantValue is { HasValue: true, Value: null })
        {
            return [];
        }

        return PayloadsFromType(type, path);
    }

    private IEnumerable<Payload> PayloadsFromType(ITypeSymbol type, IReadOnlyList<IMethodSymbol> path)
    {
        var result = ResultType(type) ?? type;
        if (result is INamedTypeSymbol union && IsResultUnion(union))
        {
            return union.TypeArguments.SelectMany(alternative => PayloadsFromType(alternative, path));
        }

        var isTypedOk = HttpSymbols.Same(result.OriginalDefinition, typedOkOfValue) || HttpSymbols.Same(result, typedOk);
        return Payloads(ResultValueType(result), isTypedOk, isTypedOk, path);
    }

    private bool IsResultUnion(INamedTypeSymbol type)
    {
        return type.MetadataName.StartsWith("Results`", StringComparison.Ordinal)
            && HttpSymbols.Same(type.OriginalDefinition, symbols.Compilation.GetTypeByMetadataName(
                "Microsoft.AspNetCore.Http.HttpResults." + type.MetadataName));
    }

    private ITypeSymbol? ResultValueType(ITypeSymbol type)
    {
        return type.AllInterfaces.FirstOrDefault(contract => HttpSymbols.Same(contract.OriginalDefinition, valueResult))?.TypeArguments[0];
    }

    private IOperation? AwaitedValue(IOperation operation)
    {
        var value = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (value is not IInvocationOperation { TargetMethod.Name: "ConfigureAwait" } call)
        {
            return value;
        }

        return IsAwaitable(call.TargetMethod.ContainingType) ? call.Instance : value;
    }

    private bool IsAwaitable(INamedTypeSymbol type)
    {
        return HttpSymbols.Same(type.OriginalDefinition, task) || HttpSymbols.Same(type.OriginalDefinition, valueTask);
    }

    private ITypeSymbol? ResultType(ITypeSymbol? type)
    {
        return type is INamedTypeSymbol named && IsAwaitable(named) ? named.TypeArguments[0] : type;
    }

    private bool IsResultHelper(IMethodSymbol method)
    {
        if (method.DeclaringSyntaxReferences.Length == 0
            || (method.IsVirtual || method.IsOverride || method.IsAbstract) && !method.IsSealed && !method.ContainingType.IsSealed)
        {
            return false;
        }

        return ResultType(method.ReturnType) is INamedTypeSymbol result
            && (HttpSymbols.Same(result, httpResult) || HttpSymbols.Implements(result, httpResult));
    }

    private bool IsResultFactory(IMethodSymbol method)
    {
        return HttpSymbols.Same(method.ContainingType, symbols.TypedResults) || HttpSymbols.Same(method.ContainingType, symbols.Results);
    }

    private IEnumerable<Payload> FactoryPayloads(IMethodSymbol method, IInvocationOperation? call, IReadOnlyList<IMethodSymbol> path)
    {
        var isTyped = HttpSymbols.Same(method.ContainingType, symbols.TypedResults);
        var type = isTyped ? ResultValueType(method.ReturnType) : method.TypeArguments.FirstOrDefault();
        if (type is null && !isTyped && call is not null)
        {
            type = HttpOperations.Unwrap(HttpOperations.Argument(call, "value")?.Value)?.Type;
        }

        return Payloads(type, ReturnsHttpOk(method.Name, call), isTyped && method.Name == "Ok", path);
    }

    private IEnumerable<Payload> Payloads(ITypeSymbol? type, bool isHttpOk, bool isTypedOk, IReadOnlyList<IMethodSymbol> path)
    {
        if (type is null && !isHttpOk)
        {
            return [];
        }

        var payload = type is null ? null : Substitute(type, symbols.Compilation, path, path.Count - 1);
        return [new Payload(payload, isHttpOk, isTypedOk)];
    }

    private static bool ReturnsHttpOk(string name, IInvocationOperation? call)
    {
        var argument = call is null ? null : HttpOperations.Argument(call, "statusCode");
        var status = HttpOperations.Unwrap(argument?.Value)?.ConstantValue;
        return name switch
        {
            "Ok" or "File" or "PhysicalFile" or "Bytes" or "Stream" or "ServerSentEvents" => true,
            "StatusCode" => status is { HasValue: true, Value: 200 },
            "Json" or "Text" or "Content" => argument is null or { ArgumentKind: ArgumentKind.DefaultValue }
                || status is { HasValue: true, Value: null or 200 },
            _ => false
        };
    }

    private static ITypeSymbol Substitute(ITypeSymbol type, Compilation compilation, IReadOnlyList<IMethodSymbol> path, int scope)
    {
        if (type is ITypeParameterSymbol parameter)
        {
            return SubstituteParameter(parameter, compilation, path, scope);
        }

        if (type is IArrayTypeSymbol array)
        {
            var element = Substitute(array.ElementType, compilation, path, scope);
            return HttpSymbols.Same(element, array.ElementType) ? type : compilation.CreateArrayTypeSymbol(element, array.Rank);
        }

        if (type is not INamedTypeSymbol named || scope < 0)
        {
            return type;
        }

        var definition = named.ConstructedFrom;
        if (named.ContainingType is { } container && Substitute(container, compilation, path, scope) is INamedTypeSymbol bound
            && !HttpSymbols.Same(container, bound))
        {
            definition = bound.GetTypeMembers(named.Name, named.Arity)
                .FirstOrDefault(member => HttpSymbols.Same(member.OriginalDefinition, named.OriginalDefinition)) ?? definition;
        }

        if (named.Arity == 0)
        {
            return definition;
        }

        var arguments = named.TypeArguments.Select(argument => Substitute(argument, compilation, path, scope)).ToArray();
        return HttpSymbols.Same(definition, named.ConstructedFrom) && arguments.SequenceEqual(named.TypeArguments, SymbolEqualityComparer.Default)
            ? named : definition.Construct(arguments);
    }

    private static ITypeSymbol SubstituteParameter(ITypeParameterSymbol parameter, Compilation compilation,
        IReadOnlyList<IMethodSymbol> path, int scope)
    {
        for (var index = scope; index >= 0; index--)
        {
            if (FindTypeArgument(parameter, path[index]) is { } argument)
            {
                return Substitute(argument, compilation, path, index - 1);
            }
        }

        return parameter;
    }

    private static ITypeSymbol? FindTypeArgument(ITypeParameterSymbol parameter, IMethodSymbol method)
    {
        if (HttpSymbols.Same(method.OriginalDefinition, parameter.DeclaringMethod?.OriginalDefinition))
        {
            return method.TypeArguments[parameter.Ordinal];
        }

        for (var owner = method.ContainingType; owner is not null; owner = owner.ContainingType)
        {
            if (HttpSymbols.Same(owner.OriginalDefinition, parameter.DeclaringType?.OriginalDefinition))
            {
                return owner.TypeArguments[parameter.Ordinal];
            }
        }

        return null;
    }

    internal readonly struct Payload(ITypeSymbol? type, bool isHttpOk, bool isTypedOk)
    {
        internal ITypeSymbol? Type { get; } = type;
        internal bool IsHttpOk { get; } = isHttpOk;
        internal bool IsTypedOk { get; } = isTypedOk;
    }
}
