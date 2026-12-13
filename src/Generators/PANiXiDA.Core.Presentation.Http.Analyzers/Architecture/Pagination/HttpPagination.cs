using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Registrations;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Pagination;

internal sealed class HttpPagination(HttpSymbols symbols, HttpRegistrations registrations, CancellationToken cancellationToken)
{
    private readonly HttpMappedHandlers handlers = new(symbols.Compilation, cancellationToken);
    private readonly HttpResultPayloads results = new(symbols, cancellationToken, reachableOnly: true);
    private readonly ConcurrentBag<RegistrationCheck> checks = [];

    internal void AnalyzeBlock(OperationBlockAnalysisContext context)
    {
        var calls = context.OperationBlocks.SelectMany(block => block.DescendantsAndSelf()).OfType<IInvocationOperation>().ToArray();
        foreach (var registration in registrations.PaginationRegistrations(calls))
        {
            Check(registration, projected: false);
        }
    }

    internal void AnalyzeEndpoint(INamedTypeSymbol endpoint)
    {
        foreach (var registration in registrations.ScopedPaginationRegistrations(endpoint))
        {
            Check(registration, projected: true);
        }
    }

    internal void Report(CompilationAnalysisContext context)
    {
        foreach (var registrationsAtLocation in checks.GroupBy(check => check.Location))
        {
            var projected = registrationsAtLocation.Any(check => check.Projected);
            var handler = registrationsAtLocation.Where(check => check.Projected == projected).Select(check => check.InvalidHandler)
                .OfType<string>().OrderBy(name => name, StringComparer.Ordinal).FirstOrDefault();
            if (handler is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.Pagination, registrationsAtLocation.Key, handler));
            }
        }
    }

    private void Check(HttpRegistrations.PaginationRegistration registration, bool projected)
    {
        var pages = DeclaredPages(registration.Produces, symbols);
        var invalid = handlers.Resolve(registration.Handler).FirstOrDefault(handler => HasMismatch(handler, pages, results, symbols));
        var name = invalid?.Expression is null ? invalid?.Method.ContainingType.Name : invalid.Method.Name;
        checks.Add(new RegistrationCheck(registration.Call.Syntax.GetLocation(), projected, name));
    }

    private static (ITypeSymbol Type, bool IsOk)[] DeclaredPages(IEnumerable<IInvocationOperation> produces, HttpSymbols symbols)
    {
        return
        [
            .. produces.SelectMany(call => HttpRouteMetadata.ContractTypes(call, HttpMemberNames.ResponseTypeParameter)
                .Where(type => IsPage(type, symbols)).Select(type => (type, HttpRouteMetadata.ProducesOk(call))))
        ];
    }

    private static bool HasMismatch(HttpMappedHandlers.Handler handler, (ITypeSymbol Type, bool IsOk)[] declaredPages,
        HttpResultPayloads results, HttpSymbols symbols)
    {
        var hasParameters = handler.Method.Parameters.Any(parameter => HttpSymbols.Same(parameter.Type, symbols.PageParameters));
        var declared = declaredPages.Where(page => page.IsOk).Select(page => page.Type).ToArray();
        var payloads = results.ForHandler(handler.Method, handler.Expression).ToArray();
        var ok = payloads.Where(payload => payload.IsHttpOk).ToArray();
        var pages = ok.Where(payload => payload.IsTypedOk).Select(payload => payload.Type).OfType<ITypeSymbol>()
            .Where(type => IsPage(type, symbols)).ToArray();

        if (!hasParameters)
        {
            return declaredPages.Length > 0 || pages.Length > 0;
        }

        return declared.Length == 0 || declared.Length != declaredPages.Length
            || (handler.Expression is not null || ok.Length > 0) && !Matches(declared, ok.Length, pages);
    }

    private static bool Matches(ITypeSymbol[] declared, int okCount, ITypeSymbol[] pages) =>
        pages.Length > 0 && pages.Length == okCount
        && declared.All(type => pages.Any(page => HttpSymbols.Same(page, type)))
        && pages.All(page => declared.Any(type => HttpSymbols.Same(page, type)));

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

    private readonly struct RegistrationCheck(Location location, bool projected, string? invalidHandler)
    {
        internal Location Location { get; } = location;
        internal bool Projected { get; } = projected;
        internal string? InvalidHandler { get; } = invalidHandler;
    }
}
