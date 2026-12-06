using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static readonly TimeSpan s_matchTimeout = TimeSpan.FromSeconds(1);
    private static readonly Regex s_routeSegment = new(@"^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_routeParameter = new(@"^\{[a-z][a-z0-9]*(?::[a-z][a-z0-9]*)?\}$", RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_name = new(@"^[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_summary = new(@"^[A-Z][A-Za-z0-9]*(?: [A-Za-z0-9]+)*$", RegexOptions.CultureInvariant, s_matchTimeout);

    private static void AnalyzeMetadata(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol? contract,
        Location fallback, bool includeSummary)
    {
        Check("Route", "a lowercase kebab-case route with lowercase parameter names", value =>
            !string.IsNullOrWhiteSpace(value) && value.Split(['/'], StringSplitOptions.RemoveEmptyEntries)
                .All(segment => s_routeSegment.IsMatch(segment) || s_routeParameter.IsMatch(segment)));
        Check("Name", "one PascalCase identifier", value => s_name.IsMatch(value));
        if (includeSummary)
        {
            Check("Summary", "sentence case with single spaces", value => s_summary.IsMatch(value));
        }

        void Check(string name, string format, Func<string, bool> valid)
        {
            var property = HttpSymbols.ContractProperty(type, contract, name);
            if (HttpMetadata.TryGetString(context.Compilation, property, context.CancellationToken, out var value, out var location)
                && !valid(value ?? string.Empty))
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.MetadataFormat, location ?? fallback, type.Name, name, format));
            }
        }
    }

    private static Location SourceLocation(ISymbol? symbol, Location fallback)
    {
        return symbol?.Locations.FirstOrDefault(location => location.IsInSource) ?? fallback;
    }
}
