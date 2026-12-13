using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A bound switch expression checks reachable registrations in the selector, guards and arms")]
    [InlineData("false", "enabled", "true", false)]
    [InlineData("true", "enabled", "true", true)]
    [InlineData("Enabled", "enabled", "true", true)]
    [InlineData("false", "true", "enabled", false)]
    [InlineData("true", "true", "enabled", true)]
    [InlineData("Enabled", "true", "enabled", true)]
    [InlineData("false", "enabled", "Record(builder)", false, true)]
    [InlineData("true", "enabled", "Record(builder)", true, true)]
    [InlineData("false", "Record(builder)", "enabled", true)]
    public async Task BoundSwitchExpressionRegistrations(string argument, string selector, string guard, bool missing,
        bool firstRouteAuthorized = false)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        var firstRoutePolicy = firstRouteAuthorized ? ".AllowAnonymous()" : string.Empty;
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static bool Enabled => Environment.TickCount > 0;

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                _ = ({{selector}}) switch
                {
                    true when {{guard}} => builder.MapGet("/first", TypedResults.NoContent){{firstRoutePolicy}},
                    _ => builder.MapGet(builder.Route, TypedResults.NoContent).RequireAuthorization()
                };
            }

            private static bool Record(EndpointMapBuilder builder)
            {
                builder.MapGet("/record", TypedResults.NoContent);
                return false;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
