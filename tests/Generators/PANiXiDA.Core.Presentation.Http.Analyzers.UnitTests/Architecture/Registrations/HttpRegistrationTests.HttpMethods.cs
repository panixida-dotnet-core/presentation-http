using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Each HTTP mapping method requires an explicit authorization decision")]
    [InlineData("builder.Map(builder.Route, Handler)")]
    [InlineData("builder.MapGet(builder.Route, Handler)")]
    [InlineData("builder.MapPost(builder.Route, Handler)")]
    [InlineData("builder.MapPut(builder.Route, Handler)")]
    [InlineData("builder.MapPatch(builder.Route, Handler)")]
    [InlineData("builder.MapDelete(builder.Route, Handler)")]
    [InlineData("""builder.MapMethods(builder.Route, ["OPTIONS"], Handler)""")]
    [InlineData("builder.MapFallback(builder.Route, Handler)")]
    public async Task AuthorizationForEachMappingMethod(string mapping)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{mapping}}.AllowAnonymous();
                {{mapping}};
            }
            private static NoContent Handler() => TypedResults.NoContent();
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        var source = await endpoint.GetTextAsync(HttpWorkspace.Token);

        diagnostic.Id.ShouldBe("PANHTTP015");
        source.ToString(diagnostic.Location.SourceSpan).ShouldBe(mapping);
        diagnostic.Location.SourceSpan.Start.ShouldBe(source.ToString().LastIndexOf(mapping, StringComparison.Ordinal));
    }
}
