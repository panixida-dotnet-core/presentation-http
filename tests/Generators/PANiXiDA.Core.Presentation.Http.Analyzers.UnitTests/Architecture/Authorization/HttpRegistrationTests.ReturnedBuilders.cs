using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A selected builder inherits policies from its actual group")]
    [InlineData("true", false)]
    [InlineData("false", true)]
    [InlineData("Environment.TickCount > 0", true)]
    public async Task AuthorizationForBoundBuilderChoice(string choose, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();");
        workspace.AddEndpoint("ListEndpoint", $$"""
            private static EndpointMapBuilder? other;

            public void Map(EndpointMapBuilder builder) =>
                Select(second: other!, choose: {{choose}}, first: builder).MapGet(builder.Route, TypedResults.NoContent);

            private static EndpointMapBuilder Select(bool choose, EndpointMapBuilder first, EndpointMapBuilder second) => choose ? first : second;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PHTTP015"] : []);
    }

    [Theory(DisplayName = "Every reachable builder return preserves the authorization of the actual endpoint builder")]
    [InlineData("Select(builder)", "", IntentGroupMapping, true)]
    [InlineData("Select(builder)", "builder.Group.RequireAuthorization();", IntentGroupMapping, false)]
    [InlineData("Select(builder).Group", "builder.Group.RequireAuthorization();", IntentGroupMapping, false)]
    [InlineData("Select(builder)", "", "EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();", false)]
    public async Task AuthorizationForReturnedBuilder(string receiver, string authorization, string group, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(group);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{authorization}}
                {{receiver}}.MapGet(builder.Route, TypedResults.NoContent);
            }

            private static EndpointMapBuilder Select(EndpointMapBuilder builder)
            {
                if (Environment.TickCount > 0) return builder;
                return builder;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A route mapped through a helper returning different groups needs policy on every possible group")]
    [InlineData("", true)]
    [InlineData(".AllowAnonymous()", false)]
    public async Task AuthorizationForReturnedGroups(string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var first = builder.MapGroup("/first").RequireAuthorization();
                var second = builder.MapGroup("/second"){{authorization}};
                Select(first, second).MapGet(builder.Route, TypedResults.NoContent);
            }

            private static RouteGroupBuilder Select(RouteGroupBuilder first, RouteGroupBuilder second)
            {
                if (Environment.TickCount > 0) return first;
                return second;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A coalesced endpoint builder inherits authorization only from the builder selected at the registration")]
    [InlineData("null", IntentGroupMapping, true)]
    [InlineData("null", "EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();", false)]
    [InlineData("MaybeOther()", "EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints).RequireAuthorization();", true)]
    public async Task AuthorizationForCoalescedEndpointBuilder(string optional, string group, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(group);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                EndpointMapBuilder? optional = {{optional}};
                var routes = optional ?? builder;
                routes.MapGet(builder.Route, TypedResults.NoContent);
            }

            private static extern EndpointMapBuilder? MaybeOther();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Metadata on a coalesced registration applies to the route it can select")]
    [InlineData("null", true)]
    [InlineData("MaybeOther()", false)]
    public async Task MetadataForCoalescedRegistration(string optional, bool registerBeforeCoalescing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        var mapping = registerBeforeCoalescing ? "var existing = builder.MapGet(builder.Route, Read);" : string.Empty;
        var fallback = registerBeforeCoalescing ? "existing" : "builder.MapGet(builder.Route, Read)";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{mapping}}
                RouteHandlerBuilder? optional = {{optional}};
                var route = optional ?? {{fallback}};
                route.AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static extern RouteHandlerBuilder? MaybeOther();
            private static IResult Read(PaginationParameters paginationParameters, SortingParameters sorting) =>
                TypedResults.Ok((PaginationResult<string>)null!);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
