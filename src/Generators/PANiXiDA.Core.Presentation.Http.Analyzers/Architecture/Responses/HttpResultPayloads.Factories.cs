using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal sealed partial class HttpResultPayloads
{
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
}
