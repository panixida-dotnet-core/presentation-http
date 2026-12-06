using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers;

namespace PANiXiDA.Core.Presentation.Http.Tests.Workspace;

internal sealed partial class HttpWorkspace : IDisposable
{
    private static readonly ImmutableArray<MetadataReference> s_references =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
    ];

    private readonly AdhocWorkspace workspace = new();
    private readonly ProjectId projectId = ProjectId.CreateNewId();

    internal HttpWorkspace(string config = "panixida_http.architecture = true", string? projectDirectory = null)
    {
        var project = ProjectInfo.Create(projectId, VersionStamp.Create(), "Sample.Presentation", "Sample.Presentation", LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest), metadataReferences: s_references);
        var solution = workspace.CurrentSolution.AddProject(project)
            .AddAnalyzerConfigDocument(DocumentId.CreateNewId(projectId), ".editorconfig", SourceText.From(
                "root = true\n[*.cs]\n" + config), filePath: "/project/.editorconfig");
        if (projectDirectory is not null)
        {
            solution = solution.AddAnalyzerConfigDocument(DocumentId.CreateNewId(projectId), ".globalconfig",
                SourceText.From($"is_global = true\nbuild_property.ProjectDir = {projectDirectory}"), filePath: "/project/.globalconfig");
        }

        workspace.TryApplyChanges(solution).ShouldBeTrue();
        Add("Imports.cs", """
            global using System;
            global using System.Threading;
            global using System.Threading.Tasks;
            global using Asp.Versioning;
            global using Microsoft.AspNetCore.Builder;
            global using Microsoft.AspNetCore.Http;
            global using Microsoft.AspNetCore.Http.HttpResults;
            global using Microsoft.AspNetCore.Routing;
            global using PANiXiDA.Core.Application.Messaging.Mediator;
            global using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            global using PANiXiDA.Core.Application.Querying.Pagination;
            global using PANiXiDA.Core.Presentation.Http.Endpoints;
            global using PANiXiDA.Core.Presentation.Http.Helpers;
            global using PANiXiDA.Core.ResultPattern;
            """);
    }

    internal static CancellationToken Token => TestContext.Current.CancellationToken;
    internal Project Project => workspace.CurrentSolution.GetProject(projectId)!;

    internal Document Add(string path, string source)
    {
        return workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(projectId), Path.GetFileName(path),
            filePath: "/project/" + path, loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Create()))));
    }

    internal Document AddGroup(string mapping = "EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();",
        string metadata = """public string Name { get; } = "Widgets";""", string accessibility = "internal")
    {
        return Add("Features/Widgets/WidgetsEndpoints.cs", $$"""
            namespace Sample.Presentation.Features.Widgets;

            {{accessibility}} sealed class WidgetsEndpoints : IEndpointGroup
            {
                public string Route => "/widgets";
                {{metadata}}
                public ApiVersion ApiVersion { get; } = new(1, 0);

                public void Map(IEndpointRouteBuilder endpoints)
                {
                    {{mapping}}
                }
            }
            """);
    }

    internal Document AddEndpoint(string name, string members, string scenario = "List", string side = "Read",
        string modifiers = "internal sealed", string metadata = """public string Route => "/";""")
    {
        return Add($"Features/Widgets/{side}/{scenario}/{name}.cs", $$"""
            using Sample.Presentation.Features.Widgets;

            namespace Sample.Presentation.Features.Widgets.{{side}}.{{scenario}};

            {{modifiers}} class {{name}} : IEndpoint<WidgetsEndpoints>
            {
                {{metadata}}
                public string Name => "{{name.Replace("Endpoint", string.Empty, StringComparison.Ordinal)}}";
                public string Summary => "List widgets";
                {{members}}
            }
            """);
    }

    internal static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(Project project)
    {
        var compilation = (await project.GetCompilationAsync(Token))!;
        compilation.GetDiagnostics(Token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        return await compilation.WithAnalyzers([new HttpArchitectureAnalyzer()], project.AnalyzerOptions).GetAnalyzerDiagnosticsAsync(Token);
    }

    public void Dispose()
    {
        workspace.Dispose();
    }
}
