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

    private static void AnalyzeGroup(SymbolAnalysisContext context, HttpSymbols symbols, HttpConventions conventions, INamedTypeSymbol type, Location location)
    {
        var feature = conventions.GroupFeature(type.ContainingNamespace);
        var pathNamespace = conventions.FileNamespace(location.SourceTree!.FilePath);
        if (feature is null || !MatchesFolder(type, conventions))
        {
            var target = pathNamespace is not null && IsGroupPath(pathNamespace, conventions) ? pathNamespace : string.Empty;
            ReportTarget(context, HttpRules.GroupLayout, location, target, type.Name, conventions.Features);
        }

        if (feature is not null)
        {
            var expected = feature + "Endpoints";
            if (type.Name != expected)
            {
                ReportTarget(context, HttpRules.GroupTypeName, location, expected, type.Name, expected);
            }

            var name = HttpSymbols.ContractProperty(type, symbols.Group, "Name");
            if (HttpMetadata.TryGetString(context.Compilation, name, context.CancellationToken, out var value, out var source)
                && value != feature)
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupName, source, type.Name, feature));
            }
        }

        foreach (var name in new[] { "Route", "Name", "ApiVersion" })
        {
            var property = HttpSymbols.ContractProperty(type, symbols.Group, name);
            if (property?.GetMethod?.DeclaredAccessibility != Accessibility.Public || property.SetMethod is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupProperty, SourceLocation(property, location), type.Name, name));
            }
        }

        AnalyzeMetadata(context, type, symbols.Group, location, includeSummary: false);
    }

    private static void AnalyzeEndpoint(SymbolAnalysisContext context, HttpSymbols symbols, HttpConventions conventions,
        HttpHandlerServices services, INamedTypeSymbol type, Location location)
    {
        if (!type.Name.EndsWith("Endpoint", StringComparison.Ordinal))
        {
            ReportTarget(context, HttpRules.EndpointSuffix, location, type.Name + "Endpoint", type.Name);
        }

        var group = symbols.EndpointGroup(type);
        var pathNamespace = conventions.FileNamespace(location.SourceTree!.FilePath);
        if (group is null || !HttpSymbols.IsConcrete(group) || conventions.GroupFeature(group.ContainingNamespace) is null
            || !conventions.IsSlice(type.ContainingNamespace, group.ContainingNamespace) || !MatchesFolder(type, conventions))
        {
            var target = group is not null && pathNamespace is not null && IsSlicePath(pathNamespace, group.ContainingNamespace, conventions)
                ? pathNamespace : string.Empty;
            ReportTarget(context, HttpRules.EndpointLayout, location, target, type.Name, conventions.Read, conventions.Write);
        }

        AnalyzeMetadata(context, type, symbols.Endpoint, location, includeSummary: true);
        AnalyzeRegistrations(context, symbols, services, type, group);
    }

    private static bool IsGroupPath(string pathNamespace, HttpConventions conventions)
    {
        var prefix = conventions.RootNamespace + "." + conventions.Features + ".";
        return pathNamespace.StartsWith(prefix, StringComparison.Ordinal) && pathNamespace.IndexOf('.', prefix.Length) < 0;
    }

    private static bool IsSlicePath(string pathNamespace, INamespaceSymbol groupNamespace, HttpConventions conventions)
    {
        var group = groupNamespace.ToDisplayString();
        return new[] { conventions.Read, conventions.Write }.Any(side =>
        {
            var prefix = group + "." + side + ".";
            return pathNamespace.StartsWith(prefix, StringComparison.Ordinal) && pathNamespace.Length > prefix.Length;
        });
    }

    private static bool MatchesFolder(INamedTypeSymbol type, HttpConventions conventions)
    {
        var expected = type.ContainingNamespace.ToDisplayString();
        return type.DeclaringSyntaxReferences.Any(part => conventions.FileNamespace(part.SyntaxTree.FilePath) == expected)
            && type.DeclaringSyntaxReferences.Where(part => !IsGeneratedPath(part.SyntaxTree.FilePath))
                .All(part => conventions.FileNamespace(part.SyntaxTree.FilePath) == expected);
    }

    internal static bool IsGeneratedPath(string path)
    {
        return path.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase);
    }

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
