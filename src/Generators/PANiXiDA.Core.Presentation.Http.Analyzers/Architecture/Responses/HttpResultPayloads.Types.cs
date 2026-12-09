using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private const string ResultUnionPrefix = "Results`";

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
        var result = ResultType(type);
        if (result is INamedTypeSymbol union && IsResultUnion(union))
        {
            return union.TypeArguments.SelectMany(alternative => PayloadsFromType(alternative, path));
        }

        var isTypedOk = HttpSymbols.Same(result.OriginalDefinition, typedOkOfValue) || HttpSymbols.Same(result, typedOk);
        return Payloads(ResultValueType(result), isTypedOk, isTypedOk, path);
    }

    private bool IsResultUnion(INamedTypeSymbol type)
    {
        return type.MetadataName.StartsWith(ResultUnionPrefix, StringComparison.Ordinal)
            && HttpSymbols.Same(type.OriginalDefinition, symbols.Compilation.GetTypeByMetadataName(
                HttpMetadataNames.AspNetHttpResultsNamespace + HttpMetadataNames.NamespaceSeparator + type.MetadataName));
    }

    private ITypeSymbol? ResultValueType(ITypeSymbol type)
    {
        return type.AllInterfaces.FirstOrDefault(contract => HttpSymbols.Same(contract.OriginalDefinition, valueResult))?.TypeArguments[0];
    }

    private IOperation? AwaitedValue(IOperation operation)
    {
        var value = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (value is not IInvocationOperation { TargetMethod.Name: nameof(Task.ConfigureAwait) } call)
        {
            return value;
        }

        return IsAwaitable(call.TargetMethod.ContainingType) ? call.Instance : value;
    }

    private bool IsAwaitable(INamedTypeSymbol type)
    {
        return HttpSymbols.Same(type.OriginalDefinition, task) || HttpSymbols.Same(type.OriginalDefinition, valueTask);
    }

    private ITypeSymbol ResultType(ITypeSymbol type)
    {
        return type is INamedTypeSymbol named && IsAwaitable(named) ? named.TypeArguments[0] : type;
    }
}
