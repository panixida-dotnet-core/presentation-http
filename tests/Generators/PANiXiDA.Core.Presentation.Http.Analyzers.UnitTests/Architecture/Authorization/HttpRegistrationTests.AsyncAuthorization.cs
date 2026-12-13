using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An authorization helper must execute its policy on the registered route")]
    [InlineData("void", "_ = After(route, new TaskCompletionSource().Task);", true)]
    [InlineData("void", "_ = Before(route, new TaskCompletionSource().Task);", false)]
    [InlineData("void", "_ = After(route, new TaskCompletionSource().Task); route.AllowAnonymous();", false)]
    [InlineData("async void", "await After(route, Task.CompletedTask);", false)]
    [InlineData("async void", "await After(route, new TaskCompletionSource().Task);", true)]
    [InlineData("async void", "await Task.CompletedTask.ConfigureAwait(false); route.RequireAuthorization();", false)]
    [InlineData("async void", "await Task.FromResult(1); route.RequireAuthorization();", false)]
    [InlineData("async void", "var pending = After(route, Task.CompletedTask); await pending.ConfigureAwait(false);", false)]
    [InlineData("async void", "var pending = After(route, new TaskCompletionSource().Task); if (Environment.TickCount > 0) await pending;", true)]
    [InlineData("async void", "var pending = After(route, Task.CompletedTask); if (Environment.TickCount > 0) await pending;", false)]
    [InlineData("async void", "_ = After(route, new TaskCompletionSource().Task); await Task.CompletedTask;", true)]
    [InlineData("async void", "await new TaskCompletionSource().Task; route.RequireAuthorization();", true)]
    [InlineData("async void", "Func<Task> authorize = async () => { await Task.CompletedTask; route.RequireAuthorization(); }; await authorize();", false)]
    [InlineData("void", "Func<Task> authorize = async () => { await new TaskCompletionSource().Task; route.RequireAuthorization(); }; _ = authorize();", true)]
    [InlineData("void", "_ = Outer(route, new TaskCompletionSource().Task);", true)]
    [InlineData("async void", "var pending = Outer(route, Task.CompletedTask); await pending.ConfigureAwait(false);", false)]
    [InlineData("async void", "var pending = Outer(route, new TaskCompletionSource().Task); if (Environment.TickCount > 0) await pending;", true)]
    [InlineData("void", "_ = OuterBefore(route, new TaskCompletionSource().Task);", false)]
    [InlineData("async void", "await Forward(route, Task.CompletedTask);", false)]
    [InlineData("async void", "var pending = ForwardLocal(route, Task.CompletedTask); await pending.ConfigureAwait(false);", false)]
    [InlineData("async void", "await ForwardDistinct(route, Task.CompletedTask);", true)]
    [InlineData("void", "_ = Forward(route, new TaskCompletionSource().Task);", true)]
    [InlineData("void", "Forward(route, Task.Delay(1)).GetAwaiter().GetResult();", false)]
    [InlineData("void", "var pending = ForwardLocal(route, Task.Delay(1)); pending.GetAwaiter().GetResult();", false)]
    [InlineData("void", "Outer(route, Task.Delay(1)).GetAwaiter().GetResult();", false)]
    [InlineData("void", "Func<Task> first = () => After(route, new TaskCompletionSource().Task); Func<Task> last = () => Task.CompletedTask; (first + last)().GetAwaiter().GetResult();", true)]
    [InlineData("void", "Func<Task> first = () => Task.CompletedTask; Func<Task> last = () => After(route, Task.Delay(1)); (first + last)().GetAwaiter().GetResult();", false)]
    [InlineData("void", "Func<Task> first = () => Before(route, new TaskCompletionSource().Task); Func<Task> last = () => Task.CompletedTask; (first + last)().GetAwaiter().GetResult();", false)]
    [InlineData("void", "if (Environment.TickCount > 0) Forward(route, Task.Delay(1)).GetAwaiter().GetResult();", true)]
    [InlineData("void", "var observer = Forward(route, Task.Delay(1)).GetAwaiter(); observer.GetResult();", false)]
    [InlineData("async void", "var pending = After(route, Task.Delay(1)); await new TaskCompletionSource().Task; pending.GetAwaiter().GetResult();", true)]
    [InlineData("void", "OuterBlocking(route, Task.Delay(1)).GetAwaiter().GetResult();", false)]
    [InlineData("void", "OuterOptional(route, Task.Delay(1)).GetAwaiter().GetResult();", true)]
    [InlineData("void", "_ = After(route, Task.Delay(1)); GetResult(); static void GetResult() { }", true)]
    [InlineData("void", "_ = After(route, Task.Delay(1)); CreateAwaiter().GetResult();", true)]
    [InlineData("void", "_ = After(route, Task.Delay(1)); new OpaqueMapping().GetAwaiter().GetResult();", true)]
    [InlineData("async void", "await using (new OpaqueMapping()) { } route.RequireAuthorization();", true)]
    [InlineData("async void", "var gate = Task.CompletedTask; gate = Task.Delay(1); await gate; route.RequireAuthorization();", true)]
    [InlineData("async void", "await OpaqueMapping.CompletedTask; route.RequireAuthorization();", true)]
    [InlineData("async void", "await OpaqueMapping.FromResult(1); route.RequireAuthorization();", true)]
    public async Task AsyncAuthorizationHelper(string signature, string useHelper, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public {{signature}} Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                {{useHelper}}
            }

            private static async Task After(RouteHandlerBuilder route, Task ready)
            {
                await ready;
                route.RequireAuthorization();
            }

            private static async Task Before(RouteHandlerBuilder route, Task ready)
            {
                route.RequireAuthorization();
                await ready;
            }

            private static async Task Outer(RouteHandlerBuilder route, Task ready) => await After(route, ready);

            private static async Task OuterBefore(RouteHandlerBuilder route, Task ready) => await Before(route, ready);

            private static Task Forward(RouteHandlerBuilder route, Task ready) => After(route, ready);

            private static Task ForwardLocal(RouteHandlerBuilder route, Task ready)
            {
                var operation = After(route, ready);
                return operation;
            }

            private static Task ForwardDistinct(RouteHandlerBuilder route, Task ready)
            {
                _ = After(route, new TaskCompletionSource().Task);
                return ready;
            }

            private static async Task OuterBlocking(RouteHandlerBuilder route, Task ready)
            {
                await ready;
                After(route, Task.Delay(1)).GetAwaiter().GetResult();
            }

            private static async Task OuterOptional(RouteHandlerBuilder route, Task ready)
            {
                var pending = After(route, ready);
                if (Environment.TickCount > 0) await pending;
            }

            private static System.Runtime.CompilerServices.TaskAwaiter CreateAwaiter() => Task.CompletedTask.GetAwaiter();

            private sealed class OpaqueMapping : IAsyncDisposable
            {
                public static Task CompletedTask => Task.Delay(1);
                public static Task FromResult(int value) => Task.Delay(value);
                public System.Runtime.CompilerServices.TaskAwaiter GetAwaiter() => Task.CompletedTask.GetAwaiter();
                public ValueTask DisposeAsync() => new(Task.Delay(1));
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A mapping and its authorization must execute in the same continuation")]
    [InlineData("var route = builder.MapGet(builder.Route, TypedResults.NoContent); await gate; route.RequireAuthorization();", true)]
    [InlineData("await gate; var route = builder.MapGet(builder.Route, TypedResults.NoContent); route.RequireAuthorization();", false)]
    [InlineData("var route = builder.MapGet(builder.Route, TypedResults.NoContent); route.RequireAuthorization(); await gate;", false)]
    public async Task AuthorizationBetweenContinuations(string body, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => _ = Register(builder, new TaskCompletionSource().Task);

            private static async Task Register(EndpointMapBuilder builder, Task gate)
            {
                {{body}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
