using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads(HttpSymbols httpSymbols, CancellationToken token)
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
    private readonly INamedTypeSymbol? httpResponse = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.HttpResponse);
    private readonly INamedTypeSymbol? task = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.TaskOfValue);
    private readonly INamedTypeSymbol? valueTask = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.ValueTaskOfValue);

    internal IEnumerable<Payload> ForHandler(IMethodSymbol method, IOperation? handler)
    {
        return ReturnedValues(method, handler, []);
    }

    private IEnumerable<Payload> ReturnedValues(IMethodSymbol method, IOperation? handler, IReadOnlyList<IMethodSymbol> visited)
    {
        var definition = HttpSymbols.MethodDefinition(method);
        if (visited.Any(previous => HttpSymbols.Same(HttpSymbols.MethodDefinition(previous), definition)))
        {
            return [];
        }

        IMethodSymbol[] path = [.. visited, method];
        if (handler is IAnonymousFunctionOperation lambda)
        {
            return Returns(lambda.Body, path);
        }

        if (!CanInspectImplementation(method))
        {
            return PayloadsFromType(BindType(method.ReturnType, path));
        }

        return HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences.SelectMany(reference =>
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

    private static bool CanInspectImplementation(IMethodSymbol method)
    {
        var canOverride = method.IsVirtual || method.IsOverride || method.IsAbstract;
        return !method.DeclaringSyntaxReferences.IsEmpty && (!canOverride || method.IsSealed || method.ContainingType.IsSealed);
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
            IObjectCreationOperation creation => HttpSymbols.Same(creation.Type!.OriginalDefinition, valueTask)
                ? ValueTaskPayloads(creation, visited) : TypedResultPayloads(creation, visited),
            IInvocationOperation call => InvocationPayloads(call, visited),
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
        if (creation.Arguments.FirstOrDefault(argument => argument.Parameter!.Name is ResultArgument or TaskArgument) is { } wrapped)
        {
            return ReadPayloads(wrapped.Value, visited);
        }

        return creation.Arguments.IsEmpty ? [] : TypedResultPayloads(creation, visited);
    }
}
