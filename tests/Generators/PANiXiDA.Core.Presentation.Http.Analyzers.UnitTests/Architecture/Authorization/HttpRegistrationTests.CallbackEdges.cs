using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A callback passed to a constructor retains a separate authorization context")]
    [InlineData("", "", true)]
    [InlineData("builder.Group.RequireAuthorization();", "", false)]
    [InlineData("", ".AllowAnonymous()", false)]
    public async Task AuthorizationForConstructorCallback(string groupPolicy, string callbackPolicy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{groupPolicy}}
                Register().AllowAnonymous();
                _ = new Lazy<RouteHandlerBuilder>(Register).Value;

                RouteHandlerBuilder Register() => builder.MapGet(builder.Route, TypedResults.NoContent){{callbackPolicy}};
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A callback inherits the policy on the actual captured nested group")]
    [InlineData("routes.RequireAuthorization();", false)]
    [InlineData("parent.AllowAnonymous();", false)]
    [InlineData("builder.MapGroup(\"/sibling\").RequireAuthorization();", true)]
    [InlineData("", true)]
    public async Task AuthorizationForCapturedNestedGroup(string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var parent = builder.MapGroup("/parent");
                var routes = parent.MapGroup("/nested");
                {{policy}}
                Array.ForEach(new[] { 0 }, _ => routes.MapGet("/", TypedResults.NoContent));
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A callback executes after authorization in its call arguments")]
    [InlineData("Array.ForEach(new[] { builder.MapGroup(\"/inline\").RequireAuthorization() }, target => target.MapGet(\"/\", TypedResults.NoContent));", false)]
    [InlineData("Array.ForEach(new[] { routes.RequireAuthorization() }, MapRoute);", false)]
    [InlineData("Array.ForEach(action: MapRoute, array: new[] { routes.RequireAuthorization() });", false)]
    [InlineData("Array.ForEach(action: MapRoute, array: new[] { Environment.TickCount > 0 ? routes.RequireAuthorization() : routes });", true)]
    [InlineData("Array.ForEach(new[] { routes }, MapRoute); routes.RequireAuthorization();", true)]
    [InlineData("Array.ForEach(new[] { routes }, _ => builder.MapGroup(\"/other\").MapGet(\"/\", TypedResults.NoContent)); routes.RequireAuthorization();", true)]
    public async Task AuthorizationInCallbackArguments(string invocation, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var routes = builder.MapGroup("/nested");
                {{invocation}}

                void MapRoute(RouteGroupBuilder target) => target.MapGet("/", TypedResults.NoContent);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Constructor arguments precede its callback but object initializers follow it")]
    [InlineData("_ = new RegistrationJob(Register, builder.Group.RequireAuthorization());", false)]
    [InlineData("_ = new RegistrationJob(Register) { Group = builder.Group.RequireAuthorization() };", true)]
    public async Task AuthorizationAroundConstructorCallback(string invocation, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{invocation}}

                void Register() => builder.MapGet(builder.Route, TypedResults.NoContent);
            }

            private sealed class RegistrationJob
            {
                internal RegistrationJob(Action callback, RouteGroupBuilder? group = null)
                {
                    Group = group;
                    callback();
                }

                internal RouteGroupBuilder? Group { get; init; }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
