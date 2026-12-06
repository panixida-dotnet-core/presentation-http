using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal sealed partial class HttpResultPayloads(HttpSymbols httpSymbols, CancellationToken token)
{
    private readonly HttpSymbols symbols = httpSymbols;
    private readonly CancellationToken cancellationToken = token;
    private readonly INamedTypeSymbol? valueResult =
        httpSymbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.IValueHttpResult`1");
    private readonly INamedTypeSymbol? httpResult = httpSymbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.IResult");
    private readonly INamedTypeSymbol? typedOk = httpSymbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.HttpResults.Ok");
    private readonly INamedTypeSymbol? typedOkOfValue = httpSymbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.HttpResults.Ok`1");
    private readonly INamedTypeSymbol? task = httpSymbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
    private readonly INamedTypeSymbol? valueTask = httpSymbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");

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
}
