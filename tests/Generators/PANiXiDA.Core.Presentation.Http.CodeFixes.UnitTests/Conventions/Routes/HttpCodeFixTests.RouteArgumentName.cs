using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "The positional route fix names the existing argument without changing its expression, factory or payload")]
    [InlineData("TypedResults.CreatedAtRoute(42, new ListEndpoint().Name, values)", "TypedResults.CreatedAtRoute(42, routeName: new ListEndpoint().Name, values)")]
    [InlineData("Results.CreatedAtRoute(new ListEndpoint().Name, values, 42)", "Results.CreatedAtRoute(routeName: new ListEndpoint().Name, values, 42)")]
    public async Task NameExistingTypedRouteArgument(string before, string after)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var creator = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { }
            private static IResult Handle(object values) => {{before}};
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(RouteNameDiagnostic);
        var solution = await ApplyAsync(creator, diagnostic);

        (await TextAsync(solution, creator)).ShouldContain(after);
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(creator.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The CreatedAtRoute fixer leaves generated files alone")]
    public async Task GeneratedRouteArgumentHasNoFix()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var document = workspace.Add("Generated/ListEndpoint.g.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "ListWidgets";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }

                private static IResult Handle() => TypedResults.CreatedAtRoute(42, new ListEndpoint().Name);
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(RouteNameDiagnostic);
        (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
    }
}
