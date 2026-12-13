using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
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
}
