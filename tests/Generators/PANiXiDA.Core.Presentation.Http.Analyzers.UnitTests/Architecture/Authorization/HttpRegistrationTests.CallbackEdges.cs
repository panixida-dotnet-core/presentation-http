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

    [Theory(DisplayName = "A multicast callback inherits only guaranteed policies from preceding targets")]
    [InlineData("Protect", "Register", false)]
    [InlineData("ProtectThroughHelper", "Register", false)]
    [InlineData("Register", "Protect", true)]
    [InlineData("choose ? Protect : Ignore", "Register", true)]
    [InlineData("choose ? Protect : ProtectThroughHelper", "Register", false)]
    [InlineData("choose ? Protect : ProtectOtherGroup", "Register", true)]
    [InlineData("(Action<int>)Ignore + Protect", "Register", false)]
    [InlineData("ProtectAsync", "Register", true)]
    [InlineData("ProtectAlternatively", "Register", true)]
    [InlineData("ProtectOtherGroup", "Register", true)]
    public async Task AuthorizationForMulticastCallbacks(string first, string second, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var choose = Environment.TickCount > 0;
                Action<int> callback = {{first}};
                callback += {{second}};
                Array.ForEach(new[] { 0 }, callback);

                void Protect(int ignored) => builder.Group.RequireAuthorization();
                void ProtectThroughHelper(int ignored) => Protect(ignored);
                void Register(int ignored) => builder.MapGet(builder.Route, TypedResults.NoContent);
                static void Ignore(int ignored) { }

                void ProtectAlternatively(int value)
                {
                    Action<int> protect = Environment.TickCount > 0 ? Protect : Ignore;
                    protect(value);
                }

                void ProtectOtherGroup(int ignored) => builder.Group.MapGroup("other").RequireAuthorization();

                async void ProtectAsync(int ignored)
                {
                    await Task.Yield();
                    builder.Group.RequireAuthorization();
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "A recursive external callback does not imply authorization for the next multicast target")]
    public async Task AuthorizationForRecursiveMulticastCallbacks()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Array.ForEach(new[] { 2 }, Dispatch);

                void Dispatch(int remaining)
                {
                    if (remaining > 0)
                    {
                        Action<int> onElement = Dispatch;
                        onElement += Register;
                        Array.ForEach(new[] { remaining - 1 }, onElement);
                    }
                }

                void Register(int ignored) => builder.MapGet(builder.Route, TypedResults.NoContent);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe([HttpDiagnosticIds.Authorization]);
    }
}
