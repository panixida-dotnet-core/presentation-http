using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static void AnalyzeEndpointLayout(SymbolAnalysisContext context, HttpConventions conventions,
        INamedTypeSymbol type, INamedTypeSymbol? group, Location[] authored)
    {
        var expected = type.ContainingNamespace.ToDisplayString();
        var misplaced = authored.FirstOrDefault(location => !string.Equals(expected,
            conventions.FileNamespace(location.SourceTree!.FilePath), StringComparison.OrdinalIgnoreCase));
        var validGroup = group is not null && HttpSymbols.IsConcrete(group) && conventions.GroupFeature(group.ContainingNamespace) is not null;
        if (validGroup && HttpConventions.IsSlice(expected, group!.ContainingNamespace) && misplaced is null)
        {
            return;
        }

        var location = misplaced ?? authored.FirstOrDefault() ?? type.Locations[0];
        var target = validGroup && authored.Length > 0
            && conventions.FileNamespace(location.SourceTree!.FilePath) is { } folder && HttpConventions.IsSlice(folder, group!.ContainingNamespace)
            ? folder : string.Empty;
        ReportTarget(context, HttpRules.EndpointLayout, location, target, type.Name, HttpConventions.ReadFolder, HttpConventions.WriteFolder);
    }
}
