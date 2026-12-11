using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Theory(DisplayName = "Strict metadata evaluates the implementation of a partial property returned by a generator")]
    [InlineData("\"List widgets\"", true)]
    [InlineData("string.Concat(\"List \", \"widgets\")", false)]
    public async Task StrictPartialMetadata(string expression, bool valid)
    {
        using var workspace = new HttpWorkspace(globalOptions: StrictMetadataConfig);
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, $$"""
            namespace {{StrictMetadataNamespace}};

            internal sealed partial class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "ListWidgets";
                public partial string Summary { get; }
                public void Map(EndpointMapBuilder builder) { }
            }
            """);
        var compilation = await CompileAsync(workspace, true, ("EndpointProperties" + SourceExtension, $$"""
            namespace {{StrictMetadataNamespace}};

            internal sealed partial class ListEndpoint
            {
                public partial string Summary => {{expression}};
            }
            """));

        (await StrictDiagnosticsAsync(compilation, workspace)).Select(diagnostic => diagnostic.Id)
            .ShouldBe(valid ? [] : [HttpDiagnosticIds.MetadataFormat]);
    }

    [Fact(DisplayName = "Strict group metadata checks Route and Name while the existing struct checks retain their scope")]
    public async Task StrictGroupMetadata()
    {
        using var workspace = new HttpWorkspace(globalOptions: StrictMetadataConfig);
        workspace.Add("Features/Widgets/WidgetsEndpoints.cs", """
            namespace Sample.Presentation.Features.Widgets;

            internal sealed class WidgetsEndpoints : IEndpointGroup
            {
                public ApiVersion ApiVersion => new(1, 0);
                public string Name => nameof(Widgets);
                public string Route => string.Concat("/", "widgets");
                public void Map(IEndpointRouteBuilder endpoints) { }
            }

            internal readonly struct StructEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => string.Concat("/", "widgets");
                public string Name => "Struct";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }
            """);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;

        var diagnostic = (await StrictDiagnosticsAsync(compilation, workspace)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(HttpDiagnosticIds.MetadataFormat);
        diagnostic.GetMessage().ShouldContain("WidgetsEndpoints.Route");
    }
}
