using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpArchitectureAnalyzerTests
{
    [Fact(DisplayName = "Configured feature folders and namespace work with constants and root routes")]
    public async Task ConfiguredFeatureFoldersAndNamespace()
    {
        using var workspace = new HttpWorkspace("""
            panixida_http.architecture = true
            panixida_http.root_namespace = Web
            panixida_http.features_folder = Areas
            panixida_http.read_folder = Queries
            """);
        workspace.Add("Areas/Widgets/WidgetsEndpoints.cs", """
            namespace Web.Areas.Widgets;

            internal sealed class WidgetsEndpoints : IEndpointGroup
            {
                public string Route { get; } = "/custom-segment/{id:guid}";
                public string Name => nameof(Widgets);
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) =>
                    EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();
            }
            """);
        workspace.Add("Areas/Widgets/Queries/List/ListEndpoint.cs", """
            namespace Web.Areas.Widgets.Queries.List;

            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                private const string Root = "/";
                public string Route { get; } = Root;
                public string Name => "ListWidgets";
                public string Summary { get { return "List widgets 12"; } }
                public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Group metadata, names, sealing and a non-generic endpoint are diagnosed")]
    public async Task GroupAndEndpointShape()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/Group.cs", """
            namespace Sample.Presentation.Features.Widgets;

            internal class Group : IEndpointGroup
            {
                public string Route { get; set; } = "/widgets";
                public string Name => "Gadgets";
                ApiVersion IEndpointGroup.ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            """);
        workspace.Add("Features/Widgets/Read/List/List.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal class List : IEndpoint
            {
                public string Route => "/Widget-items/{item-id}";
                public string Name => "List Widgets";
                public string Summary => "List  widgets.";
                public void Map(EndpointMapBuilder builder) { }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(
            ["PHTTP002", "PHTTP003", "PHTTP004", "PHTTP004", "PHTTP005", "PHTTP006", "PHTTP007", "PHTTP007",
                "PHTTP014", "PHTTP014", "PHTTP014"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Descriptor.Category == "PHttp");
    }

    [Fact(DisplayName = "Computed metadata is left to runtime and architecture is opt-in")]
    public async Task ComputedMetadataAndOptIn()
    {
        using var enabled = new HttpWorkspace();
        enabled.AddGroup(metadata: """public string Name => string.Concat("widget", "-name");""");
        (await HttpWorkspace.AnalyzeAsync(enabled.Project)).ShouldBeEmpty();

        using var disabled = new HttpWorkspace(string.Empty);
        disabled.AddGroup(metadata: """public string Name => "incorrect name";""");
        disabled.AddEndpoint("List", "public void Map(EndpointMapBuilder builder) { }", modifiers: "internal");
        (await HttpWorkspace.AnalyzeAsync(disabled.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Mapped handler and typed metadata determine the HTTP request, response and mapper")]
    public async Task MappedContracts()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapMethods(builder.Route, ["GET", "POST"], handler: Handle);
                route.Accepts(typeof(Input), "application/json");
                route.Produces<Output[]>(200);
            }

            private static Ok<Output[]> Handle(Input input) => TypedResults.Ok(Transform.Map(input));
            private static void Unmapped(SideInput value) { }
            """);
        workspace.Add("Features/Widgets/Other/Contracts.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal sealed record Input(string Name);
            internal sealed record Output(string Name);
            internal sealed record SideInput(string Name);

            [Riok.Mapperly.Abstractions.Mapper]
            internal static class Transform
            {
                internal static Output[] Map(Input input) => [new(input.Name)];
            }
            """);
        workspace.Add("MapperAttribute.cs", """
            namespace Riok.Mapperly.Abstractions;
            internal sealed class MapperAttribute : Attribute;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(
            ["PHTTP008", "PHTTP009", "PHTTP010", "PHTTP011", "PHTTP011", "PHTTP011"]);
    }
}
