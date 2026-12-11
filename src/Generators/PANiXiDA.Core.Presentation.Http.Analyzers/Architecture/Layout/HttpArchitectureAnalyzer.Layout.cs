using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static void AnalyzeEndpoint(SymbolAnalysisContext context, HttpSymbols symbols, HttpConventions conventions,
        HttpHandlerServices services, INamedTypeSymbol type, Location location)
    {
        var group = symbols.EndpointGroup(type);
        var pathNamespace = conventions.FileNamespace(location.SourceTree!.FilePath);
        if (group is null || !HttpSymbols.IsConcrete(group) || conventions.GroupFeature(group.ContainingNamespace) is null
            || !HttpConventions.IsSlice(type.ContainingNamespace, group.ContainingNamespace) || !MatchesFolder(type, conventions))
        {
            var target = group is not null && pathNamespace is not null && IsSlicePath(pathNamespace, group.ContainingNamespace)
                ? pathNamespace : string.Empty;
            ReportTarget(context, HttpRules.EndpointLayout, location, target, type.Name, HttpConventions.ReadFolder, HttpConventions.WriteFolder);
        }

        AnalyzeRegistrations(context, symbols, services, type, group);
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
            && type.DeclaringSyntaxReferences.Where(part => !HttpConventions.IsGeneratedPath(part.SyntaxTree.FilePath))
                .All(part => conventions.FileNamespace(part.SyntaxTree.FilePath) == expected);
    }
}
