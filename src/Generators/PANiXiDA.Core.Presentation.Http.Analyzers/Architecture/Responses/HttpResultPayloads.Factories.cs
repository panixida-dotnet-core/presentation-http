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
    private const string JsonResult = "Json";
    private const string TextResult = "Text";
    private const string ContentResult = "Content";
    private const string ProblemResult = "Problem";
    private const string ProblemDetailsArgument = "problemDetails";
    private const string ProblemStatusProperty = "Status";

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
        return HttpOperations.CanInspectImplementation(method, symbols.Compilation) && ResultType(method.ReturnType) is INamedTypeSymbol result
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

        var boundType = type is null ? null : BindType(type, path);
        return Payloads(boundType, ReturnsHttpOk(method.Name, call), isTyped && method.Name == HttpMemberNames.Ok);
    }

    private static IEnumerable<Payload> Payloads(ITypeSymbol? type, bool isHttpOk, bool isTypedOk)
    {
        return type is null && !isHttpOk ? [] : [new Payload(type, isHttpOk, isTypedOk)];
    }

    private static bool ReturnsHttpOk(string name, IInvocationOperation? call)
    {
        if (s_okFactories.Contains(name))
        {
            return true;
        }

        var argument = call is null ? null : HttpOperations.Argument(call, HttpMemberNames.StatusCodeParameter);
        var status = HttpOperations.Unwrap(argument?.Value)?.ConstantValue ?? default;
        return status.Value is HttpConventions.OkStatusCode
            || name == ProblemResult && call is not null && HasOkProblemDetails(call)
            || s_optionalStatusFactories.Contains(name)
            && (argument is null or { ArgumentKind: ArgumentKind.DefaultValue }
                || status is { HasValue: true, Value: null });
    }

    private static bool HasOkProblemDetails(IInvocationOperation call)
    {
        if (HttpOperations.Argument(call, ProblemDetailsArgument) is not { } details
            || HttpOperations.Unwrap(details.Value) is not IObjectCreationOperation { Initializer: { } initializer } creation
            || !HttpSymbols.Same(creation.Type, details.Parameter!.Type))
        {
            return false;
        }

        return initializer.Initializers.OfType<ISimpleAssignmentOperation>().Any(assignment =>
            assignment.Target is IPropertyReferenceOperation { Property.Name: ProblemStatusProperty }
            && HttpOperations.Unwrap(assignment.Value)!.ConstantValue.Value is HttpConventions.OkStatusCode);
    }
}
