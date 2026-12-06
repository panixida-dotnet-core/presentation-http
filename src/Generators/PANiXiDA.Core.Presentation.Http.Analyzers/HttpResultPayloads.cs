using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal sealed class HttpResultPayloads(HttpSymbols symbols, CancellationToken cancellationToken)
{
    private readonly INamedTypeSymbol? valueResult =
        symbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.IValueHttpResult`1");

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
            IConversionOperation conversion when conversion.Type is INamedTypeSymbol union
                && union.MetadataName.StartsWith("Results`", StringComparison.Ordinal)
                && HttpSymbols.Same(union.OriginalDefinition, symbols.Compilation.GetTypeByMetadataName(
                    "Microsoft.AspNetCore.Http.HttpResults." + union.MetadataName)) =>
                ReadPayloads(conversion.Operand, visited),
            IInvocationOperation call when call.TargetMethod.Name == "FromResult"
                && (HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task"))
                    || HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask"))) =>
                ReadPayloads(HttpOperations.Argument(call, "result")?.Value, visited),
            IObjectCreationOperation creation when HttpSymbols.Same(creation.Type?.OriginalDefinition,
                symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1")) =>
                ReadPayloads(creation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "result")?.Value, visited),
            IInvocationOperation call when IsResultFactory(call.TargetMethod) =>
                FactoryPayloads(call.TargetMethod, HttpOperations.Unwrap(HttpOperations.Argument(call, "value")?.Value)?.Type, visited),
            IInvocationOperation call when call.TargetMethod.Name == "ToHttpResult" && HttpOperations.IsDeclaredBy(call, symbols.ResultMapper) =>
                HttpOperations.ResolveLocalValue(HttpOperations.Argument(call, "onSuccess")?.Value, cancellationToken) switch
                {
                    IAnonymousFunctionOperation callback => Returns(callback.Body, visited),
                    IMethodReferenceOperation callback when IsResultFactory(callback.Method) => FactoryPayloads(callback.Method, null, visited),
                    IMethodReferenceOperation callback => ReturnedValues(callback.Method, callback, visited),
                    _ => []
                },
            IConditionalOperation conditional => ReadPayloads(conditional.WhenTrue, visited)
                .Concat(ReadPayloads(conditional.WhenFalse, visited)),
            ISwitchExpressionOperation choice => choice.Arms.SelectMany(arm => ReadPayloads(arm.Value, visited)),
            IAwaitOperation awaited => ReadPayloads(AwaitedValue(awaited.Operation), visited),
            ILocalReferenceOperation local => ReadPayloads(HttpOperations.LocalValue(local, cancellationToken), visited),
            _ => []
        };
    }

    private IOperation? AwaitedValue(IOperation operation)
    {
        var value = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (value is not IInvocationOperation { TargetMethod.Name: "ConfigureAwait" } call)
        {
            return value;
        }

        var type = call.TargetMethod.ContainingType.OriginalDefinition;
        return HttpSymbols.Same(type, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1"))
            || HttpSymbols.Same(type, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1"))
            ? call.Instance
            : value;
    }

    private bool IsResultFactory(IMethodSymbol method)
    {
        return HttpSymbols.Same(method.ContainingType, symbols.TypedResults) || HttpSymbols.Same(method.ContainingType, symbols.Results);
    }

    private IEnumerable<Payload> FactoryPayloads(IMethodSymbol method, ITypeSymbol? untypedValue, IReadOnlyList<IMethodSymbol> path)
    {
        var isTyped = HttpSymbols.Same(method.ContainingType, symbols.TypedResults);
        var type = isTyped
            ? method.ReturnType.AllInterfaces.FirstOrDefault(contract => HttpSymbols.Same(contract.OriginalDefinition, valueResult))?.TypeArguments[0]
            : method.TypeArguments.FirstOrDefault() ?? untypedValue;
        var isOk = method.Name == "Ok";
        if (type is null && !isOk)
        {
            return [];
        }

        var payload = type is null ? null : Substitute(type, symbols.Compilation, path, path.Count - 1);
        return [new Payload(payload, isOk, isTyped)];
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

    internal readonly struct Payload(ITypeSymbol? type, bool isOk, bool isTyped)
    {
        internal ITypeSymbol? Type { get; } = type;
        internal bool IsOk { get; } = isOk;
        internal bool IsTyped { get; } = isTyped;
    }
}
