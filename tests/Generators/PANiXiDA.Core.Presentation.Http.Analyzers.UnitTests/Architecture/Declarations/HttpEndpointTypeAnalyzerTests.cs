using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    private const string SourceExtension = ".cs";
    private const string GeneratedExtension = ".g.cs";
    private const string WidgetsGroup = "Features/Widgets/WidgetsEndpoints";
    private const string ItemsGroup = "Features/Items/ItemsEndpoints";
    private const string WidgetsScenario = "Features/Widgets/Read/List/Endpoints";

    [Theory(DisplayName = "Authored and generated HTTP classes obey the same CLR naming and sealing rules")]
    [InlineData(SourceExtension, false)]
    [InlineData(GeneratedExtension, false)]
    [InlineData(SourceExtension, true)]
    public async Task EndpointAndGroupDeclarations(string extension, bool useGenerator)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        var sources = new (string Path, string Source)[]
        {
            (WidgetsGroup + extension, """
                namespace Sample.Presentation.Features.Widgets;

                internal sealed class WidgetsEndpoints : IEndpointGroup
                {
                    public string Route => "/widgets";
                    public string Name => "Widgets";
                    public ApiVersion ApiVersion => new(1, 0);
                    public void Map(IEndpointRouteBuilder endpoints) { }
                }
                """),
            (ItemsGroup + extension, """
                namespace Sample.Presentation.Features.Items;

                internal class ItemsEndpoints : IEndpointGroup
                {
                    public string Route => "/items";
                    public string Name => "Items";
                    public ApiVersion ApiVersion => new(1, 0);
                    public void Map(IEndpointRouteBuilder endpoints) { }
                }
                """),
            (WidgetsScenario + extension, """
                namespace Sample.Presentation.Features.Widgets.Read.List;

                internal abstract class WidgetBase : IEndpoint<WidgetsEndpoints>
                {
                    public string Route => "/";
                    public string Name => "ListWidgets";
                    public string Summary => "List widgets";
                    public void Map(EndpointMapBuilder builder) { }
                }

                internal sealed class ListEndpoint : WidgetBase;
                internal sealed class List : WidgetBase;
                internal sealed record DetailsEndpoint<T> : IEndpoint<WidgetsEndpoints>
                {
                    public string Route => "/details";
                    public string Name => "WidgetDetails";
                    public string Summary => "Get widget details";
                    public void Map(EndpointMapBuilder builder) { }
                }

                internal class RefreshEndpoint : WidgetBase;

                internal readonly struct WidgetList : IEndpoint<WidgetsEndpoints>
                {
                    public string Route => "/";
                    public string Name => "WidgetList";
                    public string Summary => "List widgets";
                    public void Map(EndpointMapBuilder builder) { }
                }

                internal class Unrelated;
                """)
        };

        var compilation = await CompileAsync(workspace, useGenerator, sources);
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => (diagnostic.Id, Name: Identifier(diagnostic))).Order().ShouldBe(
        [
            (HttpDiagnosticIds.EndpointSuffix, "DetailsEndpoint"),
            (HttpDiagnosticIds.EndpointSuffix, "List"),
            (HttpDiagnosticIds.Sealed, "ItemsEndpoints"),
            (HttpDiagnosticIds.Sealed, "RefreshEndpoint")
        ]);
    }

    private static async Task<Compilation> CompileAsync(HttpWorkspace workspace, bool useGenerator, params (string Path, string Source)[] sources)
    {
        if (!useGenerator)
        {
            foreach (var (path, source) in sources)
            {
                workspace.Add(path, source);
            }

            return (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        }

        var input = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var driver = CSharpGeneratorDriver.Create(new EndpointGenerator(sources).AsSourceGenerator())
            .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, HttpWorkspace.Token);
        diagnostics.ShouldBeEmpty();
        driver.GetRunResult().GeneratedTrees.Length.ShouldBe(sources.Length);
        return output;
    }

    private static string Identifier(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan);

    private sealed class EndpointGenerator((string Path, string Source)[] sources) : IIncrementalGenerator
    {
        private const string GeneratedHeader = "// <auto-generated/>\n";

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output =>
            {
                foreach (var (path, source) in sources)
                {
                    output.AddSource(path, GeneratedHeader + source);
                }
            });
        }
    }
}
