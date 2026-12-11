using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Authorization shared across selected routes receives a single diagnostic without automatic removal")]
    [InlineData("")]
    [InlineData(".RequireAuthorization()")]
    public async Task AuthorizationFixPreservesPolicyAcrossRouteSelection(string authorization)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        var document = workspace.AddEndpoint(EndpointClass, $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = Environment.TickCount > 0
                    ? builder.MapGet(builder.Route, Handler).RequireAuthorization()
                    : builder.MapPost(builder.Route, Handler){{authorization}};
                route.RequireAuthorization();
            }
            private static IResult Handler() => TypedResults.NoContent();
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(RedundantAuthorizationDiagnostic);
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(document.Id)!, diagnostic)).ShouldBeEmpty();
    }
}
