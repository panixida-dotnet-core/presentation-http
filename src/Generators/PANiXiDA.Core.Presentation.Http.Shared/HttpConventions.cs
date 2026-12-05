using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal sealed class HttpConventions
{
    private HttpConventions(AnalyzerConfigOptions options, AnalyzerConfigOptions global, string assemblyName)
    {
        Enabled = options.TryGetValue("panixida_http.architecture", out var enabled) && enabled == "true";
        RootNamespace = Value(options, "root_namespace", assemblyName);
        ProjectDirectory = global.TryGetValue("build_property.ProjectDir", out var directory)
            ? directory.Replace('\\', '/').TrimEnd('/') + "/" : null;
        Features = Value(options, "features_folder", "Features");
        Read = Value(options, "read_folder", "Read");
        Write = Value(options, "write_folder", "Write");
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
        var prefix = RootNamespace + "." + Features + ".";
        var name = ns.ToDisplayString();
        return name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length
            && name.IndexOf('.', prefix.Length) < 0
            ? name.Substring(prefix.Length)
            : null;
    }

    internal bool IsSlice(INamespaceSymbol ns, INamespaceSymbol groupNamespace)
    {
        var prefix = groupNamespace.ToDisplayString() + ".";
        var name = ns.ToDisplayString();
        if (!name.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = name.Substring(prefix.Length).Split('.');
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

        var folders = directory.Split('/');
        var features = ProjectDirectory is null ? Array.IndexOf(folders, Features) : folders[0] == Features ? 0 : -1;
        return features >= 0 && features + 1 < folders.Length
            ? RootNamespace + "." + string.Join(".", folders.Skip(features))
            : null;
    }

    internal static string Directory(string path)
    {
        var normalized = path.Replace('\\', '/');
        var separator = normalized.LastIndexOf('/');
        return separator < 0 ? string.Empty : normalized.Substring(0, separator);
    }

    private static string Value(AnalyzerConfigOptions options, string key, string fallback)
    {
        return options.TryGetValue("panixida_http." + key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : fallback;
    }
}
