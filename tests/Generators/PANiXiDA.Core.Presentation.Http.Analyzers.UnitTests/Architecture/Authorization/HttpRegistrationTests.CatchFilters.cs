using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A bound catch filter establishes authorization only when it can recover to the policy")]
    [InlineData("true", "recover", "", false)]
    [InlineData("false", "recover", "", true)]
    [InlineData("false", "!recover", "", false)]
    [InlineData("true", "recover && true", "", false)]
    [InlineData("true", "recover || FailFilter()", "", false)]
    [InlineData("true", "FailFilter() || recover", "", true)]
    [InlineData("true", "recover", "return;", true)]
    [InlineData("true", "recover", "if (Environment.TickCount > 0) return;", true)]
    [InlineData("true", "recover", "if (!recover) return;", false)]
    public async Task AuthorizationAfterBoundRecoveryFilter(string argument, string filter, string recovery, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route, {{argument}});
                }
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route, bool recover)
            {
                try { throw new InvalidOperationException(); }
                catch when ({{filter}}) { {{recovery}} }
                route.RequireAuthorization();
            }

            private static bool FailFilter() => throw new ArgumentException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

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
                catch when ({{filter}}) { ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent); }
                catch { }
            }

            private static bool RecordInFilter(EndpointMapBuilder builder)
            {
                ((IEndpointRouteBuilder)builder).MapGet("/filter", TypedResults.NoContent);
                return true;
            }

            private static extern dynamic DynamicCondition();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(Enumerable.Repeat(HttpDiagnosticIds.Authorization, missing));
    }
}
