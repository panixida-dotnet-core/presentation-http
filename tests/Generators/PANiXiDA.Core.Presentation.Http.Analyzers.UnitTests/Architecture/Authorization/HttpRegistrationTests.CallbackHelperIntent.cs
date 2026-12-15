using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A callback inside a mapping helper inherits an earlier policy on the same builder")]
    [InlineData("builder.Group.RequireAuthorization(); Register(builder);", false)]
    [InlineData("Protect(builder); Relay(builder);", false)]
    [InlineData("Protect(builder); if (Environment.TickCount > 0) Register(builder);", false)]
    [InlineData("if (Environment.TickCount > 0) Protect(builder); Register(builder);", true)]
    [InlineData("Register(builder); Protect(builder);", true)]
    [InlineData("Protect(Other); Register(builder);", true)]
    [InlineData("Register(builder); Protect(builder); Register(builder);", true)]
    [InlineData("Protect(builder); Relay(builder); Register(Other);", true)]
    public async Task AuthorizationForCallbacksInsideHelpers(string statements, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{statements}}
            }

            private static void Protect(EndpointMapBuilder routes) => routes.Group.RequireAuthorization();
            private static void Relay(EndpointMapBuilder routes) => Register(routes);

            private static void Register(EndpointMapBuilder routes) =>
                Array.ForEach(new[] { 0 }, _ => routes.MapGet(routes.Route, TypedResults.NoContent));

            private static extern EndpointMapBuilder Other { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
