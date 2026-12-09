using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "CreatedAtRoute requires the contract name on a concrete endpoint instance")]
    [InlineData("TypedResults.CreatedAtRoute()", "TypedResults.CreatedAtRoute()", true)]
    [InlineData("TypedResults.CreatedAtRoute(routeName: null)", "null", true)]
    [InlineData("Results.CreatedAtRoute(routeName: new LocalEndpoint().Name)", "new LocalEndpoint().Name", true)]
    [InlineData("Results.CreatedAtRoute(routeName: new ShowEndpoint().Name)", "", false)]
    [InlineData("TypedResults.Ok(new LocalEndpoint().CreatedAtRoute())", "", false)]
    public async Task CreatedRouteShape(string expression, string target, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ShowEndpoint", "public void Map(EndpointMapBuilder builder) { }");
        var document = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static IResult Handle() => {{expression}};
            private sealed class LocalEndpoint
            {
                public string Name => "Local";
                public string CreatedAtRoute() => Name;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        if (invalid)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Id.ShouldBe("PANHTTP012");
            var text = await document.GetTextAsync(HttpWorkspace.Token);
            text.ToString(diagnostic.Location.SourceSpan).ShouldBe(target);
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }
}
