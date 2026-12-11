using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Layout;

public sealed partial class HttpEndpointGroupAnalyzer
{
    private const char DirectorySeparator = '/';
    private const string IntermediateFolder = "obj/";
    private const string FeaturePlaceholder = "<Feature>";

    private static void AnalyzeGroupLayout(SymbolAnalysisContext context, INamedTypeSymbol type, HttpConventions conventions,
        ConcurrentDictionary<Location, string> authored, Location location, string? feature)
    {
        var folders = type.Locations.Where(authored.ContainsKey).Select(part => (Location: part, Namespace: FolderNamespace(authored[part], conventions)))
            .ToArray();
        var expected = feature is null ? FeatureNamespace(conventions, FeaturePlaceholder) : type.ContainingNamespace.ToDisplayString();
        var violation = folders.FirstOrDefault(folder => !string.Equals(folder.Namespace, expected, StringComparison.OrdinalIgnoreCase));
        if (feature is not null && violation.Location is null)
        {
            return;
        }

        var target = feature is null && folders.Length == type.DeclaringSyntaxReferences.Length
            && folders[0].Namespace is { } folderNamespace
            && folders.All(folder => string.Equals(folder.Namespace, folderNamespace, StringComparison.Ordinal))
            ? folderNamespace : string.Empty;
        context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupLayout, violation.Location ?? location, Target(target), type.Name, expected));
    }

    private static bool IsVirtualSource(string path, HttpConventions conventions)
    {
        var directory = HttpConventions.Directory(path);
        if (conventions.ProjectDirectory is { } project && directory.StartsWith(project, StringComparison.OrdinalIgnoreCase))
        {
            return directory.Substring(project.Length).StartsWith(IntermediateFolder, StringComparison.OrdinalIgnoreCase);
        }

        return directory.Length > 0 && directory[0] != DirectorySeparator && directory.IndexOf(':') < 0
            && directory.IndexOf(DirectorySeparator) > 0;
    }

    private static string? FolderNamespace(string path, HttpConventions conventions)
    {
        var directory = HttpConventions.Directory(path);
        if (conventions.ProjectDirectory is { } project)
        {
            if (!directory.StartsWith(project, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            directory = directory.Substring(project.Length);
        }

        var folders = directory.Split(DirectorySeparator);
        if (folders.Length < 2 || conventions.ProjectDirectory is not null && folders.Length != 2
            || !string.Equals(folders[folders.Length - 2], HttpConventions.FeaturesFolder, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var feature = folders[folders.Length - 1];
        return feature.Length > 0 && feature.IndexOf('.') < 0 ? FeatureNamespace(conventions, feature) : null;
    }

    private static string FeatureNamespace(HttpConventions conventions, string feature) =>
        $"{conventions.RootNamespace}.{HttpConventions.FeaturesFolder}.{feature}";
}
