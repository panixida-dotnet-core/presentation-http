using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Theory(DisplayName = "Partial HTTP types are checked once using all declarations")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PartialEndpoint(bool useGenerator, bool isValid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var typeName = isValid ? "ListEndpoint" : "List";
        var sealedModifier = isValid ? "sealed " : string.Empty;
        var generatedPart = (Path: WidgetsScenario + GeneratedExtension, Source: $$"""
                namespace Sample.Presentation.Features.Widgets.Read.List;

                internal {{sealedModifier}}partial class {{typeName}} : IEndpoint<WidgetsEndpoints>
                {
                    public string Route => "/";
                    public string Name => "ListWidgets";
                    public string Summary => "List widgets";
                    public void Map(EndpointMapBuilder builder) { }
                }
                """);
        if (!useGenerator)
        {
            workspace.Add(generatedPart.Path, generatedPart.Source);
        }

        workspace.Add(WidgetsScenario + SourceExtension, $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal partial class {{typeName}};
            """);

        var compilation = await CompileAsync(workspace, useGenerator, useGenerator ? [generatedPart] : []);
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(isValid
            ? [] : [HttpDiagnosticIds.EndpointSuffix, HttpDiagnosticIds.Sealed]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Location.SourceTree!.FilePath.EndsWith(WidgetsScenario + SourceExtension));
    }

    [Theory(DisplayName = "Generated partial groups are sealed if any declaration seals the class")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeneratedPartialGroup(bool isSealed)
    {
        using var workspace = new HttpWorkspace();
        var sealedModifier = isSealed ? "sealed " : string.Empty;
        var compilation = await CompileAsync(workspace, useGenerator: true,
            (WidgetsGroup + SourceExtension, """
                namespace Sample.Presentation.Features.Widgets;

                internal partial class WidgetsEndpoints : IEndpointGroup
                {
                    public string Route => "/widgets";
                    public string Name => "Widgets";
                    public ApiVersion ApiVersion => new(1, 0);
                    public void Map(IEndpointRouteBuilder endpoints) { }
                }
                """),
            (WidgetsGroup + GeneratedExtension, $$"""
                namespace Sample.Presentation.Features.Widgets;

                internal {{sealedModifier}}partial class WidgetsEndpoints;
                """));

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(isSealed ? [] : [HttpDiagnosticIds.Sealed]);
    }
}
