using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Only reachable catch handlers and executable filters can register endpoints")]
    [InlineData("false", "enabled", 0)]
    [InlineData("true", "enabled", 1)]
    [InlineData("Environment.TickCount > 0", "enabled", 1)]
    [InlineData("false", "enabled && RecordInFilter(builder)", 0)]
    [InlineData("false", "RecordInFilter(builder) && enabled", 1)]
    [InlineData("true", "RecordInFilter(builder) && enabled", 2)]
    [InlineData("true", "RecordInFilter(builder) || enabled", 2)]
    [InlineData("true", "DynamicCondition() && false", 1)]
    public async Task AuthorizationForRegistrationsInCatchFilters(string argument, string filter, int missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                try { throw new InvalidOperationException(); }
                catch when ({{filter}}) { builder.MapGet(builder.Route, TypedResults.NoContent); }
                catch { }
            }

            private static bool RecordInFilter(EndpointMapBuilder builder)
            {
                builder.MapGet("/filter", TypedResults.NoContent);
                return true;
            }

            private static extern dynamic DynamicCondition();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(Enumerable.Repeat(HttpDiagnosticIds.Authorization, missing));
    }
}
