using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Conventions applied to a conditional selection cover each route created by that selection")]
    [InlineData("({0} ? {1} : {2}).RequireAuthorization().Produces<PaginationResult<ItemResponse>>();")]
    [InlineData("var route = {0} ? {1} : {2}; route.RequireAuthorization().Produces<PaginationResult<ItemResponse>>();")]
    [InlineData("var route = ({0}) switch {{ true => {1}, _ => {2} }}; route.RequireAuthorization().Produces<PaginationResult<ItemResponse>>();")]
    [InlineData("({0} ? {1} : ({0} ? {2} : {1})).RequireAuthorization().Produces<PaginationResult<ItemResponse>>();")]
    public async Task ConventionsAfterSelectingRoute(string mapping)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        var statement = string.Format(System.Globalization.CultureInfo.InvariantCulture, mapping,
            "Environment.TickCount > 0", "builder.MapGet(builder.Route, Handle)", "builder.MapPost(builder.Route, Handle)");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { {{statement}} }
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Selecting a previously registered route does not authorize every route in the selection")]
    [InlineData("Environment.TickCount > 0 ? first : second", "")]
    [InlineData("Environment.TickCount switch { 0 => first, _ => second }", "")]
    [InlineData("Environment.TickCount > 0 ? first : second", "if (Environment.TickCount > 0)")]
    public async Task ConventionsAfterSelectingExistingRoute(string selection, string condition)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var first = builder.MapGet(builder.Route, Handle);
                var second = builder.MapPost(builder.Route, Handle);
                var route = {{selection}};
                {{condition}} route.RequireAuthorization();
            }
            private static IResult Handle() => TypedResults.NoContent();
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).Select(diagnostic => diagnostic.Id).ShouldBe(["PHTTP015", "PHTTP015"]);
    }
}
