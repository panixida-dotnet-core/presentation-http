using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Pagination;

internal sealed class HttpPagination(HttpSymbols symbols, HttpRegistrations registrations, CancellationToken cancellationToken)
{
    private const string AnonymousHandlerName = "the mapped handler";
    private const string UnresolvedHandlerMessage =
        "Resolve the handler on this registration by using a method group, a lambda or a delegate with a statically known target";
    private readonly HttpMappedHandlers handlers = new(symbols.Compilation, cancellationToken);
    private readonly HttpResultPayloads results = new(symbols, cancellationToken, reachableOnly: true);
    private readonly ConcurrentBag<RegistrationCheck> checks = [];
    private readonly ConcurrentDictionary<Location, bool> reachability = [];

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
        foreach (var registration in registrations.ScopedPaginationRegistrations(endpoint, MarkReachability))
        {
            Check(registration, projected: true);
        }
    }

    internal void Report(CompilationAnalysisContext context)
    {
        foreach (var registrationsAtLocation in checks.GroupBy(check => check.Location))
        {
            if (reachability.TryGetValue(registrationsAtLocation.Key, out var reachable) && !reachable)
            {
                continue;
            }

            var projected = registrationsAtLocation.Any(check => check.Projected);
            var registrationsToReport = registrationsAtLocation.Where(check => check.Projected == projected).ToArray();
            var message = registrationsToReport.Any(check => check.Unresolved)
                ? UnresolvedHandlerMessage : MismatchMessage(registrationsToReport);
            if (message is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.Pagination, registrationsAtLocation.Key, message));
            }
        }
    }

    private static string? MismatchMessage(IEnumerable<RegistrationCheck> registrationsToReport)
    {
        var handler = registrationsToReport.Select(check => check.InvalidHandler)
            .OfType<string>().OrderBy(name => name, StringComparer.Ordinal).FirstOrDefault();
        return handler is null ? null : $"Align {handler} on this registration: PaginationParameters with SortingParameters, paginated Produces (HTTP 200), and the matching paginated TypedResults.Ok response must agree";
    }

    private void MarkReachability(Location location, bool reachable) =>
        reachability.AddOrUpdate(location, reachable, (_, previous) => previous || reachable);

    private void Check(HttpRegistrations.PaginationRegistration registration, bool projected)
    {
        var pages = registration.Produces.Where(response => IsPage(response.Type, symbols)).ToArray();
        var candidates = handlers.Resolve(registration.Handler).ToArray();
        var unresolved = candidates.Any(handler => handler is null);
        var invalid = unresolved ? null : candidates.OfType<HttpMappedHandlers.Handler>().FirstOrDefault(handler => HasMismatch(handler, pages));
        var name = invalid switch
        {
            null => null,
            { Method.Name.Length: 0 } => AnonymousHandlerName,
            _ => invalid.Method.Name
        };
        checks.Add(new RegistrationCheck(registration.Call.Syntax.GetLocation(), projected, unresolved, name));
    }

    private bool HasMismatch(HttpMappedHandlers.Handler handler, HttpRegistrations.PaginationResponse[] declaredPages)
    {
        var scope = handler.Value.Scope;
        var payloadReader = handler.Value.Resolve is { } resolver
            ? new HttpResultPayloads(symbols, cancellationToken, reachableOnly: true, resolveHandlerValue: resolver)
            : results;
        IMethodSymbol[] path = [.. scope, handler.Method];
        var hasParameters = handler.Method.Parameters.Any(parameter =>
            HttpSymbols.Same(HttpTypeArguments.Bind(parameter.Type, symbols.Compilation, path), symbols.PageParameters));
        var declared = declaredPages.Where(page => page.IsOk).Select(page => page.Type).ToArray();
        var payloads = payloadReader.ForHandler(handler.Method, handler.Expression, scope).ToArray();
        var ok = payloads.Where(payload => payload.IsHttpOk).ToArray();
        var pages = ok.Where(payload => payload.IsTypedOk).Select(payload => payload.Type).OfType<ITypeSymbol>()
            .Where(type => IsPage(type, symbols)).ToArray();

        if (!hasParameters)
        {
            return declaredPages.Length > 0 || pages.Length > 0;
        }

        var hasSorting = handler.Method.Parameters.Any(parameter => parameter.RefKind == RefKind.None
            && HttpSymbols.Same(HttpTypeArguments.Bind(parameter.Type, symbols.Compilation, path), symbols.SortingParameters));
        return !hasSorting || declared.Length == 0 || declared.Length != declaredPages.Length || !Matches(declared, ok.Length, pages);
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

    private readonly struct RegistrationCheck(Location location, bool projected, bool unresolved, string? invalidHandler)
    {
        internal Location Location { get; } = location;
        internal bool Projected { get; } = projected;
        internal bool Unresolved { get; } = unresolved;
        internal string? InvalidHandler { get; } = invalidHandler;
    }
}
