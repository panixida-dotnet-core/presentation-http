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

    [Theory(DisplayName = "A source callback retains its own authorization when it calls a local mapping helper")]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { builder.Group.RequireAuthorization(); Register(); });", false)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { Protect(builder); Register(); });", false)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => Register().AllowAnonymous());", false)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { if (Environment.TickCount > 0) Protect(builder); Register(); });", true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { Protect(builder); Register(); }); Array.ForEach(new[] { 1 }, _ => Register());", true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => Array.ForEach(new[] { 0 }, ignored => { Protect(builder); Register(); }));", false)]
    public async Task AuthorizationInsideCallbacksCallingLocalHelpers(string statements, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{statements}}

                RouteHandlerBuilder Register() => builder.MapGet(builder.Route, TypedResults.NoContent);
            }

            private static void Protect(EndpointMapBuilder builder) => builder.Group.RequireAuthorization();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A mapping helper is checked both in Map and inside external callbacks")]
    [InlineData("Register().AllowAnonymous(); Array.ForEach(new[] { 0 }, _ => Register());", true)]
    [InlineData("Register(); Array.ForEach(new[] { 0 }, _ => Register());", true)]
    [InlineData("Register().AllowAnonymous(); Array.ForEach(new[] { 0 }, _ => Register().AllowAnonymous());", false)]
    [InlineData("Register().AllowAnonymous(); Array.ForEach(new[] { 0 }, _ => RegisterIf(false));", false)]
    public async Task AuthorizationForSharedCallbackRegistration(string statements, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{statements}}

                RouteHandlerBuilder Register() => builder.MapGet(builder.Route, TypedResults.NoContent);
                void RegisterIf(bool enabled)
                {
                    if (enabled) Register();
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
