using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal static class HttpPagination
{
    internal static void Analyze(SymbolAnalysisContext context, HttpSymbols symbols, HttpRegistrations.Registration registration,
        IMethodSymbol handler, IEnumerable<IInvocationOperation> produces, IReadOnlyList<HttpResultPayloads.Payload> payloads)
    {
        if (symbols.PageParameters is null || symbols.PageResult is null)
        {
            return;
        }

        var hasParameters = handler.Parameters.Any(parameter => HttpSymbols.Same(parameter.Type, symbols.PageParameters));
        var declaredPages = produces.SelectMany(call => call.TargetMethod.TypeArguments.Concat(
                call.Arguments.Where(argument => argument.Parameter?.Name == HttpMemberNames.ResponseTypeParameter).Select(argument => HttpOperations.Unwrap(argument.Value))
                    .OfType<ITypeOfOperation>().Select(typeOf => typeOf.TypeOperand))
            .Where(type => IsPage(type, symbols))
            .Select(type => new { Type = type, IsOk = HttpOperations.Argument(call, HttpMemberNames.StatusCodeParameter)?.Value.ConstantValue is { HasValue: true, Value: HttpConventions.OkStatusCode } }))
            .ToArray();
        var declared = declaredPages.Where(page => page.IsOk).Select(page => page.Type).ToArray();
        var ok = payloads.Where(payload => payload.IsHttpOk).ToArray();
        var pages = ok.Where(payload => payload.IsTypedOk).Select(payload => payload.Type).OfType<ITypeSymbol>()
            .Where(type => IsPage(type, symbols)).ToArray();

        if (hasParameters
            ? declared.Length == 0 || declared.Length != declaredPages.Length || pages.Length == 0 || pages.Length != ok.Length
                || declared.Any(type => !pages.Any(page => HttpSymbols.Same(page, type)))
                || pages.Any(type => !declared.Any(page => HttpSymbols.Same(page, type)))
            : declaredPages.Length > 0 || pages.Length > 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.Pagination, registration.Call.Syntax.GetLocation(), handler.Name));
        }
    }

    private static bool IsPage(ITypeSymbol type, HttpSymbols symbols)
    {
        if (IsPageResult(type, symbols))
        {
            return true;
        }

        IPropertySymbol? page = null;
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>().Where(property =>
                !property.IsStatic && !property.IsIndexer && property.GetMethod?.DeclaredAccessibility == Accessibility.Public
                    && IsPageResult(property.Type, symbols)))
            {
                if (page is not null && (page.Name != property.Name || !HttpSymbols.Same(page.Type, property.Type)))
                {
                    return false;
                }

                page ??= property;
            }
        }

        return page is not null;
    }

    private static bool IsPageResult(ITypeSymbol type, HttpSymbols symbols)
    {
        return HttpSymbols.Same(type.OriginalDefinition, symbols.PageResult);
    }
}
