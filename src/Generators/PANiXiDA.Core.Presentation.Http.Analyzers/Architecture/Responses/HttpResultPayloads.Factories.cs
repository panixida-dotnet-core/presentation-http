using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private const string ValueArgument = "value";
    private const string FileResult = "File";
    private const string PhysicalFileResult = "PhysicalFile";
    private const string BytesResult = "Bytes";
    private const string StreamResult = "Stream";
    private const string ServerSentEventsResult = "ServerSentEvents";
    private const string StatusCodeResult = "StatusCode";
    private const string JsonResult = "Json";
    private const string TextResult = "Text";
    private const string ContentResult = "Content";

    private static readonly HashSet<string> s_okFactories = new(StringComparer.Ordinal)
    {
        HttpMemberNames.Ok, FileResult, PhysicalFileResult, BytesResult, StreamResult, ServerSentEventsResult
    };
    private static readonly HashSet<string> s_optionalStatusFactories = new(StringComparer.Ordinal)
    {
        JsonResult, TextResult, ContentResult
    };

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
            type = HttpOperations.Unwrap(HttpOperations.Argument(call, ValueArgument)?.Value)?.Type;
        }

        return Payloads(type, ReturnsHttpOk(method.Name, call), isTyped && method.Name == HttpMemberNames.Ok, path);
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
        if (s_okFactories.Contains(name))
        {
            return true;
        }

        var argument = call is null ? null : HttpOperations.Argument(call, HttpMemberNames.StatusCodeParameter);
        var status = HttpOperations.Unwrap(argument?.Value)?.ConstantValue;
        if (name == StatusCodeResult)
        {
            return status is { HasValue: true, Value: HttpConventions.OkStatusCode };
        }

        return s_optionalStatusFactories.Contains(name)
            && (argument is null or { ArgumentKind: ArgumentKind.DefaultValue }
                || status is { HasValue: true, Value: null or HttpConventions.OkStatusCode });
    }
}
