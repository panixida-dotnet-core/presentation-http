using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private const string RouteSegmentPattern = @"^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$";
    private const string RouteParameterPattern = @"^\{[a-z][a-z0-9]*(?::[a-z][a-z0-9]*)?\}$";
    private const string NamePattern = @"^[A-Z][A-Za-z0-9]*$";
    private const string SummaryPattern = @"^[A-Z][A-Za-z0-9]*(?: [A-Za-z0-9]+)*$";
    private const string RouteFormat = "a lowercase kebab-case route with lowercase parameter names";
    private const string NameFormat = "one PascalCase identifier";
    private const string SummaryFormat = "sentence case with single spaces";

    private static readonly TimeSpan s_matchTimeout = TimeSpan.FromSeconds(1);
    private static readonly Regex s_routeSegment = new(RouteSegmentPattern, RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_routeParameter = new(RouteParameterPattern, RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_name = new(NamePattern, RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_summary = new(SummaryPattern, RegexOptions.CultureInvariant, s_matchTimeout);

    private static void AnalyzeMetadata(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol? contract,
        bool includeSummary)
    {
        Check(HttpMemberNames.Route, RouteFormat, value =>
            !string.IsNullOrWhiteSpace(value) && value.Split(['/'], StringSplitOptions.RemoveEmptyEntries)
                .All(segment => s_routeSegment.IsMatch(segment) || s_routeParameter.IsMatch(segment)));
        Check(HttpMemberNames.Name, NameFormat, value => s_name.IsMatch(value));
        if (includeSummary)
        {
            Check(HttpMemberNames.Summary, SummaryFormat, value => s_summary.IsMatch(value));
        }

        void Check(string name, string format, Func<string, bool> valid)
        {
            var property = HttpSymbols.ContractProperty(type, contract, name);
            if (HttpMetadata.ConstantString(context.Compilation, property, context.CancellationToken) is { } metadata
                && !valid(metadata.Value ?? string.Empty))
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.MetadataFormat, metadata.Location, type.Name, name, format));
            }
        }
    }

    private static Location SourceLocation(ISymbol? symbol, Location fallback)
    {
        return symbol?.Locations.FirstOrDefault(location => location.IsInSource) ?? fallback;
    }
}
