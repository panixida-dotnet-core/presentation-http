using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Declarations;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Layout;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

internal sealed class HttpWorkspace : IDisposable
{
    private const string TrustedAssemblies = "TRUSTED_PLATFORM_ASSEMBLIES";
    private const string TestAssembly = "Sample.Presentation";
    private const string ProjectPath = "/project/";
    private const string GlobalConfigName = ".globalconfig";

    private static readonly ImmutableArray<MetadataReference> s_references =
    [
        .. ((string)AppContext.GetData(TrustedAssemblies)!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
    ];

    private readonly AdhocWorkspace workspace = new();
    private readonly ProjectId projectId = ProjectId.CreateNewId();

    internal HttpWorkspace(string? projectDirectory = null, string? globalOptions = null)
    {
        var project = ProjectInfo.Create(projectId, VersionStamp.Create(), TestAssembly, TestAssembly, LanguageNames.CSharp,
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest), metadataReferences: s_references);
        var solution = workspace.CurrentSolution.AddProject(project);
        if (projectDirectory is not null || globalOptions is not null)
        {
            var projectOption = projectDirectory is null ? string.Empty : $"build_property.ProjectDir = {projectDirectory}\n";
            solution = solution.AddAnalyzerConfigDocument(DocumentId.CreateNewId(projectId), GlobalConfigName,
                SourceText.From($"is_global = true\n{projectOption}{globalOptions}"), filePath: ProjectPath + GlobalConfigName);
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
            filePath: ProjectPath + path, loader: TextLoader.From(TextAndVersion.Create(SourceText.From(source), VersionStamp.Create()))));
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

    internal static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(Project project, params string[] expectedErrors)
    {
        var compilation = (await project.GetCompilationAsync(Token))!;
        return await AnalyzeAsync(compilation, project.AnalyzerOptions, expectedErrors);
    }

    internal static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(Compilation compilation, AnalyzerOptions options, params string[] expectedErrors)
    {
        compilation.GetDiagnostics(Token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Id).Order(StringComparer.Ordinal).ShouldBe(expectedErrors.Order(StringComparer.Ordinal));
        return await compilation.WithAnalyzers([new HttpArchitectureAnalyzer(), new HttpEndpointTypeAnalyzer(), new HttpEndpointGroupAnalyzer()], options)
            .GetAnalyzerDiagnosticsAsync(Token);
    }

    public void Dispose()
    {
        workspace.Dispose();
    }
}
