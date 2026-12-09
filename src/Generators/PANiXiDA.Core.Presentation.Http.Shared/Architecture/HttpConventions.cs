using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Architecture;

internal sealed class HttpConventions
{
    private const string ConfigurationPrefix = "panixida_http.";
    private const string ArchitectureOption = ConfigurationPrefix + "architecture";
    private const string RootNamespaceOption = "root_namespace";
    private const string ProjectDirectoryOption = "build_property.ProjectDir";
    private const string FeaturesFolderOption = "features_folder";
    private const string ReadFolderOption = "read_folder";
    private const string WriteFolderOption = "write_folder";
    private const string DefaultFeaturesFolder = "Features";
    private const string DefaultReadFolder = "Read";
    private const string DefaultWriteFolder = "Write";
    private const string EnabledValue = "true";
    private const char DirectorySeparator = '/';
    private const char AlternateDirectorySeparator = '\\';

    internal const string GroupSuffix = "Endpoints";
    internal const string EndpointSuffix = "Endpoint";
    internal const string MapperSuffix = "Mapper";
    internal const string RequestSuffix = "Request";
    internal const string ResponseSuffix = "Response";
    internal const string GeneratedFileSuffix = ".g.cs";
    internal const string DiagnosticCategory = "PPresentationHttp";
    internal const int OkStatusCode = 200;

    private HttpConventions(AnalyzerConfigOptions options, AnalyzerConfigOptions global, string assemblyName)
    {
        Enabled = options.TryGetValue(ArchitectureOption, out var enabled) && enabled == EnabledValue;
        RootNamespace = Value(options, RootNamespaceOption, assemblyName);
        ProjectDirectory = global.TryGetValue(ProjectDirectoryOption, out var directory)
            ? directory.Replace(AlternateDirectorySeparator, DirectorySeparator).TrimEnd(DirectorySeparator) + DirectorySeparator : null;
        Features = Value(options, FeaturesFolderOption, DefaultFeaturesFolder);
        Read = Value(options, ReadFolderOption, DefaultReadFolder);
        Write = Value(options, WriteFolderOption, DefaultWriteFolder);
    }

    internal bool Enabled { get; }
    internal string RootNamespace { get; }
    private string? ProjectDirectory { get; }
    internal string Features { get; }
    internal string Read { get; }
    internal string Write { get; }

    internal static HttpConventions For(AnalyzerConfigOptionsProvider options, SyntaxTree tree, Compilation compilation)
    {
        return new HttpConventions(options.GetOptions(tree), options.GlobalOptions, compilation.AssemblyName ?? string.Empty);
    }

    internal string? GroupFeature(INamespaceSymbol ns)
    {
        var prefix = RootNamespace + HttpMetadataNames.NamespaceSeparator + Features + HttpMetadataNames.NamespaceSeparator;
        var name = ns.ToDisplayString();
        return name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length
            && name.IndexOf(HttpMetadataNames.NamespaceSeparatorChar, prefix.Length) < 0
            ? name.Substring(prefix.Length)
            : null;
    }

    internal bool IsSlice(INamespaceSymbol ns, INamespaceSymbol groupNamespace)
    {
        var prefix = groupNamespace.ToDisplayString() + HttpMetadataNames.NamespaceSeparator;
        var name = ns.ToDisplayString();
        if (!name.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = name.Substring(prefix.Length).Split(HttpMetadataNames.NamespaceSeparatorChar);
        return parts.Length >= 2 && (parts[0] == Read || parts[0] == Write);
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
        var features = Array.IndexOf(folders, Features);
        return features >= 0 && (ProjectDirectory is null || features == 0) && features + 1 < folders.Length
            ? RootNamespace + HttpMetadataNames.NamespaceSeparator + string.Join(HttpMetadataNames.NamespaceSeparator, folders.Skip(features))
            : null;
    }

    internal static string Directory(string path)
    {
        var normalized = path.Replace(AlternateDirectorySeparator, DirectorySeparator);
        var separator = normalized.LastIndexOf(DirectorySeparator);
        return separator < 0 ? string.Empty : normalized.Substring(0, separator);
    }

    private static string Value(AnalyzerConfigOptions options, string key, string fallback)
    {
        return options.TryGetValue(ConfigurationPrefix + key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : fallback;
    }
}
