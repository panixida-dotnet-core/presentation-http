using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpArchitectureAnalyzerTests
{
    [Theory(DisplayName = "Group layout uses the project folder and offers a namespace only for a feature root")]
    [InlineData("Features/Widgets/WidgetsEndpoints.cs", "Sample.Presentation", "Sample.Presentation.Features.Widgets")]
    [InlineData("Features/Widgets/WidgetsEndpoints.cs", "Web.Features.Widgets", "Sample.Presentation.Features.Widgets")]
    [InlineData("Areas/Widgets/WidgetsEndpoints.cs", "Sample.Presentation.Areas.Widgets", "")]
    [InlineData("Features/Widgets/Read/WidgetsEndpoints.cs", "Sample.Presentation", "")]
    [InlineData("Other/Features/Widgets/WidgetsEndpoints.cs", "Sample.Presentation", "")]
    [InlineData("Features/WidgetsEndpoints.cs", "Sample.Presentation", "")]
    [InlineData("Features/Widgets/WidgetsEndpoints.cs", "Sample.Presentation.Features.Widgets", null)]
    [InlineData("Other/WidgetsEndpoints.cs", "Sample.Presentation.Features.Widgets", "")]
    public async Task GroupLayoutRelativeToProject(string file, string layoutNamespace, string? target)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project/host");
        workspace.Add("host/" + file, $$"""
            namespace {{layoutNamespace}};

            internal sealed class WidgetsEndpoints : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        if (target is null)
        {
            diagnostics.ShouldBeEmpty();
            return;
        }

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PHTTP001");
        diagnostic.Properties.Values.ShouldBe([target]);
        diagnostic.Location.SourceTree!.FilePath.ShouldEndWith(file);
    }

    [Theory(DisplayName = "Matching user declarations control partial group layout")]
    [InlineData("WidgetsEndpoints.g.cs", false)]
    [InlineData("WidgetsEndpoints.generated.cs", false)]
    [InlineData("WidgetsEndpoints.cs", true)]
    public async Task GeneratedPartialDoesNotChangeGroupLayout(string filename, bool misplaced)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/WidgetsEndpoints.cs", """
            namespace Sample.Presentation.Features.Widgets;

            internal sealed partial class WidgetsEndpoints : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            """);
        workspace.Add("Generated/" + filename, """
            namespace Sample.Presentation.Features.Widgets;
            internal sealed partial class WidgetsEndpoints;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(misplaced ? ["PHTTP001"] : []);
    }

    [Fact(DisplayName = "An endpoint's existing layout rule still ignores its generated partial declaration")]
    public async Task GeneratedEndpointPartialDoesNotChangeLayout()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Generated/ListEndpoint.g.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed partial class ListEndpoint;
            """);
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) { }", modifiers: "internal sealed partial");

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The endpoint layout still requires every authored declaration in its scenario")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndpointPartOutsideItsScenario(bool partial)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        if (partial)
        {
            workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) { }", modifiers: "internal sealed partial");
        }

        var member = partial ? string.Empty : "public void Map(EndpointMapBuilder builder) { }";
        var metadata = partial ? string.Empty : """
            public string Route => "/";
            public string Name => "ListWidgets";
            public string Summary => "List widgets";
            """;
        workspace.Add("Other/ListEndpoint.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal sealed partial class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                {{metadata}}
                {{member}}
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe("PHTTP005");
    }

    [Theory(DisplayName = "A constant route is checked even when the other metadata is computed")]
    [InlineData("""public string Route { get => ""; }""")]
    [InlineData(@"public string Route => null!;")]
    public async Task EmptyOrNullRoute(string route)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) { }", metadata: route);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP014");
        diagnostic.GetMessage().ShouldContain("Route");
    }
}
