using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Selected subgroups retain registrations and apply authorization on each possible path")]
    [InlineData("""builder.MapGroup("/a") : builder.MapGroup("/b")""", "", "", "PHTTP015,PHTTP017")]
    [InlineData("""builder.MapGroup("/a").RequireAuthorization() : builder.MapGroup("/b")""", "", "", "PHTTP015,PHTTP017")]
    [InlineData("""builder.MapGroup("/a").RequireAuthorization() : builder.MapGroup("/b").AllowAnonymous()""", "", "", "PHTTP017")]
    [InlineData("""builder.MapGroup("/a").RequireAuthorization() : builder.MapGroup("/b").RequireAuthorization()""", "", ".RequireAuthorization()", "PHTTP016,PHTTP017")]
    [InlineData("""builder.MapGroup("/a").RequireAuthorization() : builder.MapGroup("/b")""", "", ".RequireAuthorization()", "PHTTP017")]
    [InlineData("first : second", "group.RequireAuthorization();", "", "PHTTP017")]
    [InlineData("first : second", "if (Environment.TickCount > 0) group.RequireAuthorization();", "", "PHTTP015,PHTTP017")]
    public async Task ConditionalEndpointSubgroups(string selection, string policy, string convention, string expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var first = builder.MapGroup("/first");
                var second = builder.MapGroup("/second");
                var group = Environment.TickCount > 0 ? {{selection}};
                {{policy}}
                group.MapGroup("/leaf").MapGet(builder.Route, Handle){{convention}};
            }
            private static NoContent Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(expected.Split(','));
    }

    [Theory(DisplayName = "Group authorization is inherited only when every selected route group declares it")]
    [InlineData(".RequireAuthorization()", ".RequireAuthorization()", "PHTTP016")]
    [InlineData("", "", "PHTTP015")]
    [InlineData("", ".RequireAuthorization()", null)]
    public async Task SwitchSelectedEndpointGroup(string secondPolicy, string endpointPolicy, string? expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup($$"""
            var group = Environment.TickCount switch
            {
                0 => endpoints.MapGroup("/a").RequireAuthorization(),
                _ => endpoints.MapGroup("/b"){{secondPolicy}}
            };
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(group, endpoints.ServiceProvider);
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent){{endpointPolicy}};
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(expected is null ? [] : [expected]);
    }
}
