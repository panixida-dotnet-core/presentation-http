using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Architecture;

internal sealed class HttpConventions
{
    private const char DirectorySeparator = '/';
    private const char AlternateDirectorySeparator = '\\';
    private const string GeneratedSourceSuffix = ".generated.cs";
    private const string IntermediateFolder = "obj/";

    internal const string ProjectDirectoryOption = "build_property.ProjectDir";
    internal const string FeaturesFolder = "Features";
    internal const string ReadFolder = "Read";
    internal const string WriteFolder = "Write";
    internal const string GroupSuffix = "Endpoints";
    internal const string EndpointSuffix = "Endpoint";
    internal const string MapperSuffix = "Mapper";
    internal const string RequestSuffix = "Request";
    internal const string ResponseSuffix = "Response";
    internal const string GeneratedFileSuffix = ".g.cs";
    internal const string DiagnosticCategory = "PHttp";
    internal const int OkStatusCode = 200;

    internal HttpConventions(string? assemblyName, string? projectDirectory)
    {
        RootNamespace = assemblyName ?? string.Empty;
        ProjectDirectory = projectDirectory is null ? null
            : projectDirectory.Replace(AlternateDirectorySeparator, DirectorySeparator).TrimEnd(DirectorySeparator) + DirectorySeparator;
    }

    internal string RootNamespace { get; }
    internal string? ProjectDirectory { get; }

    internal string? GroupFeature(INamespaceSymbol ns)
    {
        var prefix = RootNamespace + HttpMetadataNames.NamespaceSeparator + FeaturesFolder + HttpMetadataNames.NamespaceSeparator;
        var name = ns.ToDisplayString();
        return name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length
            && name.IndexOf(HttpMetadataNames.NamespaceSeparatorChar, prefix.Length) < 0
            ? name.Substring(prefix.Length)
            : null;
    }

    internal static bool IsSlice(string name, INamespaceSymbol groupNamespace)
    {
        var prefix = groupNamespace.ToDisplayString() + HttpMetadataNames.NamespaceSeparator;
        if (!name.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = name.Substring(prefix.Length).Split(HttpMetadataNames.NamespaceSeparatorChar);
        return parts.Length >= 2 && parts[0] is ReadFolder or WriteFolder;
    }

    internal string? FileNamespace(string path)
    {
        var directory = Directory(path);
        if (ProjectDirectory is { } project)
        {
            if (!directory.StartsWith(project, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            directory = directory.Substring(project.Length);
        }

        var folders = directory.Split(DirectorySeparator);
        var features = Array.FindIndex(folders, folder => string.Equals(folder, FeaturesFolder, StringComparison.OrdinalIgnoreCase));
        return features >= 0 && (ProjectDirectory is null || features == 0) && features + 1 < folders.Length
            && folders.Skip(features + 1).All(folder => folder.Length > 0 && folder.IndexOf(HttpMetadataNames.NamespaceSeparatorChar) < 0)
            ? RootNamespace + HttpMetadataNames.NamespaceSeparator + FeaturesFolder + HttpMetadataNames.NamespaceSeparator
                + string.Join(HttpMetadataNames.NamespaceSeparator, folders.Skip(features + 1))
            : null;
    }

    internal bool IsVirtualSource(string path)
    {
        var directory = Directory(path);
        if (ProjectDirectory is { } project && directory.StartsWith(project, StringComparison.OrdinalIgnoreCase))
        {
            return directory.Substring(project.Length).StartsWith(IntermediateFolder, StringComparison.OrdinalIgnoreCase);
        }

        return directory.Length > 0 && directory[0] != DirectorySeparator && directory.IndexOf(':') < 0
            && directory.IndexOf(DirectorySeparator) > 0;
    }

    internal static string Directory(string path)
    {
        var normalized = path.Replace(AlternateDirectorySeparator, DirectorySeparator);
        var separator = normalized.LastIndexOf(DirectorySeparator);
        return separator < 0 ? string.Empty : normalized.Substring(0, separator);
    }

    internal static bool IsGeneratedPath(string path) =>
        path.EndsWith(GeneratedFileSuffix, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(GeneratedSourceSuffix, StringComparison.OrdinalIgnoreCase);
}
