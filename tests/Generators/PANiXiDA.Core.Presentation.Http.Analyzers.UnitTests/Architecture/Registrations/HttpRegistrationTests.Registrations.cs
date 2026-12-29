using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Fact(DisplayName = "Struct groups and endpoints follow the same registration and layout rules")]
    public async Task StructEndpointsAndGroups()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/WidgetsEndpoints.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal readonly struct WidgetsEndpoints : IEndpointGroup
            {
                public string Route => "widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) => EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal readonly struct ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "List";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            }
            """);
        workspace.AddEndpoint("CreateEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle).AllowAnonymous();
            private static IResult Handle() => TypedResults.CreatedAtRoute(routeName: new Sample.Presentation.Features.Widgets.Read.List.ListEndpoint().Name);
            """, scenario: "Create", side: "Write");

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe("PHTTP015");
    }

    [Theory(DisplayName = "Authorization and response conventions stay with their route in conditional expressions")]
    [InlineData("Environment.TickCount > 0 ? {0} : {1}")]
    [InlineData("Environment.TickCount switch {{ 0 => {0}, _ => {1} }}")]
    public async Task ConditionalRouteConventions(string expression)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        var mapping = string.Format(System.Globalization.CultureInfo.InvariantCulture, expression,
            "builder.MapGet(builder.Route, Handle).RequireAuthorization().Produces<PaginationResult<ItemResponse>>()",
            "builder.MapPost(builder.Route, Handle).AllowAnonymous().Produces<PaginationResult<ItemResponse>>()");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { _ = {{mapping}}; }
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Framework conventions keep authorization and response metadata on the same route")]
    [InlineData("MapToApiVersion(new ApiVersion(1, 0))", false)]
    [InlineData("IsApiVersionNeutral()", false)]
    [InlineData("RequireCors(\"Browser\")", false)]
    [InlineData("RequireRateLimiting(\"Browser\")", false)]
    [InlineData("CacheOutput()", false)]
    [InlineData("WithRequestTimeout(TimeSpan.FromSeconds(1))", true)]
    public async Task FluentRouteConventions(string convention, bool producesFirst)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.Add("DependencyInjection.cs", "global using Microsoft.Extensions.DependencyInjection;");
        const string produces = ".Produces<PaginationResult<ItemResponse>>()";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle)
                {{(producesFirst ? produces : "")}}.{{convention}}.RequireAuthorization(){{(producesFirst ? "" : produces)}};
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
