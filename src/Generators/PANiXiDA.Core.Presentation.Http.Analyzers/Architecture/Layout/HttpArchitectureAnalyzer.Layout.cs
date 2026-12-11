using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private const string GeneratedSourceSuffix = ".generated.cs";

    private static void AnalyzeGroup(SymbolAnalysisContext context, HttpSymbols symbols, HttpConventions conventions, INamedTypeSymbol type, Location location)
    {
        var feature = conventions.GroupFeature(type.ContainingNamespace);
        var pathNamespace = conventions.FileNamespace(location.SourceTree!.FilePath);
        if (feature is null || !MatchesFolder(type, conventions))
        {
            var target = pathNamespace is not null && IsGroupPath(pathNamespace, conventions) ? pathNamespace : string.Empty;
            ReportTarget(context, HttpRules.GroupLayout, location, target, type.Name, HttpConventions.FeaturesFolder);
        }

        if (feature is not null)
        {
            var expected = feature + HttpConventions.GroupSuffix;
            if (type.Name != expected)
            {
                ReportTarget(context, HttpRules.GroupTypeName, location, expected, type.Name, expected);
            }

            var name = HttpSymbols.ContractProperty(type, symbols.Group, HttpMemberNames.Name);
            if (HttpMetadata.ConstantString(context.Compilation, name, context.CancellationToken) is { } property
                && property.Value != feature)
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupName, property.Location, type.Name, feature));
            }
        }

        foreach (var name in new[] { HttpMemberNames.Route, HttpMemberNames.Name, HttpMemberNames.ApiVersion })
        {
            var property = HttpSymbols.ContractProperty(type, symbols.Group, name);
            if (property?.GetMethod?.DeclaredAccessibility != Accessibility.Public || property.SetMethod is not null)
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupProperty, SourceLocation(property, location), type.Name, name));
            }
        }

        AnalyzeMetadata(context, type, symbols.Group, includeSummary: false);
    }

    private static void AnalyzeEndpoint(SymbolAnalysisContext context, HttpSymbols symbols, HttpConventions conventions,
        HttpHandlerServices services, INamedTypeSymbol type, Location location)
    {
        if (!type.Name.EndsWith(HttpConventions.EndpointSuffix, StringComparison.Ordinal))
        {
            ReportTarget(context, HttpRules.EndpointSuffix, location, type.Name + HttpConventions.EndpointSuffix, type.Name);
        }

        var group = symbols.EndpointGroup(type);
        var pathNamespace = conventions.FileNamespace(location.SourceTree!.FilePath);
        if (group is null || !HttpSymbols.IsConcrete(group) || conventions.GroupFeature(group.ContainingNamespace) is null
            || !HttpConventions.IsSlice(type.ContainingNamespace, group.ContainingNamespace) || !MatchesFolder(type, conventions))
        {
            var target = group is not null && pathNamespace is not null && IsSlicePath(pathNamespace, group.ContainingNamespace)
                ? pathNamespace : string.Empty;
            ReportTarget(context, HttpRules.EndpointLayout, location, target, type.Name, HttpConventions.ReadFolder, HttpConventions.WriteFolder);
        }

        AnalyzeMetadata(context, type, symbols.Endpoint, includeSummary: true);
        AnalyzeRegistrations(context, symbols, services, type, group);
    }

    private static bool IsGroupPath(string pathNamespace, HttpConventions conventions)
    {
        var prefix = conventions.RootNamespace + HttpMetadataNames.NamespaceSeparator + HttpConventions.FeaturesFolder + HttpMetadataNames.NamespaceSeparator;
        return pathNamespace.IndexOf(HttpMetadataNames.NamespaceSeparatorChar, prefix.Length) < 0;
    }

    private static bool IsSlicePath(string pathNamespace, INamespaceSymbol groupNamespace)
    {
        var group = groupNamespace.ToDisplayString();
        return new[] { HttpConventions.ReadFolder, HttpConventions.WriteFolder }.Any(side =>
        {
            var prefix = group + HttpMetadataNames.NamespaceSeparator + side + HttpMetadataNames.NamespaceSeparator;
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
        return path.EndsWith(HttpConventions.GeneratedFileSuffix, StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(GeneratedSourceSuffix, StringComparison.OrdinalIgnoreCase);
    }
}
