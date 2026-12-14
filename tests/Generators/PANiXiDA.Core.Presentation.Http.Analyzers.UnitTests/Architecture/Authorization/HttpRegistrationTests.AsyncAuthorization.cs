using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An authorization helper must execute its policy on the registered route")]
    [InlineData("void", "_ = After(route, new TaskCompletionSource().Task);", true)]
    [InlineData("void", "_ = AfterOptionalWait(route, false);", false)]
    [InlineData("void", "_ = AfterOptionalWait(route, true);", true)]
    [InlineData("void", "_ = AfterOptionalWait(route, Environment.TickCount > 0);", true)]
    [InlineData("void", "AfterOptionalWait(route, true).Wait();", false)]
    [InlineData("void", "_ = AfterOptionalLoopWait(route, false);", false)]
    [InlineData("void", "_ = AfterOptionalLoopWait(route, true);", true)]
    [InlineData("void", "_ = AfterOptionalLoopWait(route, Environment.TickCount > 0);", true)]
    [InlineData("void", "AfterOptionalLoopWait(route, true).Wait();", false)]
    [InlineData("void", "_ = AfterOptionalDoWait(route, true);", false)]
    [InlineData("void", "_ = AfterOptionalDoWait(route, false);", true)]
    [InlineData("void", "_ = Before(route, new TaskCompletionSource().Task);", false)]
    [InlineData("void", "_ = After(route, new TaskCompletionSource().Task); route.AllowAnonymous();", false)]
    [InlineData("async void", "await After(route, Task.CompletedTask);", false)]
    [InlineData("async void", "await After(route, new TaskCompletionSource().Task);", true)]
    [InlineData("async void", "await Task.CompletedTask.ConfigureAwait(false); route.RequireAuthorization();", false)]
    [InlineData("async void", "await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing); route.RequireAuthorization();", false)]
    [InlineData("async void", "await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding); route.RequireAuthorization();", true)]
    [InlineData("void", "_ = AfterConfiguredCompletion(route, ConfigureAwaitOptions.None);", false)]
    [InlineData("void", "_ = AfterConfiguredCompletion(route, ConfigureAwaitOptions.SuppressThrowing);", false)]
    [InlineData("void", "_ = AfterConfiguredCompletion(route, ConfigureAwaitOptions.ForceYielding);", true)]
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
    [InlineData("void", "Forward(route, Task.Delay(1)).WaitAsync(CancellationToken.None).GetAwaiter().GetResult();", false)]
    [InlineData("void", "After(route, Task.Delay(1)).WaitAsync(Timeout.InfiniteTimeSpan, new CancellationToken(false)).GetAwaiter().GetResult();", false)]
    [InlineData("void", "After(route, Task.Delay(1)).WaitAsync(TimeSpan.Zero).GetAwaiter().GetResult();", true)]
    [InlineData("void", "After(route, Task.Delay(1)).WaitAsync(new CancellationToken(true)).GetAwaiter().GetResult();", true)]
    [InlineData("void", "ValueTaskPolicy(route).AsTask().GetAwaiter().GetResult();", false)]
    [InlineData("void", "ValueTaskResultPolicy(route).AsTask().Wait();", false)]
    [InlineData("void", "Task.WhenAll(ValueTaskPolicy(route).AsTask()).Wait();", false)]
    [InlineData("void", "ValueTaskPolicy(route).AsTask().WaitAsync(TimeSpan.Zero).GetAwaiter().GetResult();", true)]
    [InlineData("void", "Task.FromResult(After(route, Task.Delay(1))).Unwrap().GetAwaiter().GetResult();", false)]
    [InlineData("void", "var outer = Task.FromResult(After(route, Task.Delay(1))); outer.Unwrap().Wait();", false)]
    [InlineData("void", "Task.FromResult(Task.FromResult(After(route, Task.Delay(1)))).Unwrap().Unwrap().Wait();", false)]
    [InlineData("void", "Task.FromResult(After(route, Task.Delay(1))).WaitAsync(CancellationToken.None).Unwrap().Wait();", false)]
    [InlineData("void", "_ = Task.FromResult(After(route, Task.Delay(1))).GetAwaiter().GetResult();", true)]
    [InlineData("void", "Task.FromResult(After(route, Task.Delay(1))).Unwrap().WaitAsync(TimeSpan.Zero).Wait();", true)]
    [InlineData("void", "UnrelatedTask(After(route, Task.Delay(1))).Unwrap().Wait();", true)]
    [InlineData("void", "var outer = Task.FromResult(After(route, Task.Delay(1))); outer = UnrelatedTask(Task.CompletedTask); outer.Unwrap().Wait();", true)]
    [InlineData("void", "After(route, Task.Delay(1)).Wait();", false)]
    [InlineData("void", "After(route, Task.Delay(1)).Wait(Timeout.Infinite);", false)]
    [InlineData("void", "After(route, Task.Delay(1)).Wait(CancellationToken.None);", false)]
    [InlineData("void", "After(route, Task.Delay(1)).Wait(Timeout.InfiniteTimeSpan);", false)]
    [InlineData("void", "_ = AfterWithResult(route, Task.Delay(1)).Result;", false)]
    [InlineData("void", "var pending = AfterWithResult(route, Task.Delay(1)); _ = pending.Result;", false)]
    [InlineData("void", "var pending = AfterWithResult(route, new TaskCompletionSource().Task); _ = nameof(pending.Result);", true)]
    [InlineData("void", "_ = AfterWithResult(route, new TaskCompletionSource().Task); _ = new OpaqueMapping().Result;", true)]
    [InlineData("void", "Task.WhenAll(After(route, Task.Delay(1))).GetAwaiter().GetResult();", false)]
    [InlineData("void", "Task.WhenAll(After(route, Task.Delay(1))).ConfigureAwait(false).GetAwaiter().GetResult();", false)]
    [InlineData("void", "var tasks = new[] { After(route, Task.Delay(1)) }; Task.WaitAll(tasks);", false)]
    [InlineData("void", "Task.WaitAll(millisecondsTimeout: Timeout.Infinite, tasks: [After(route, Task.Delay(1))]);", false)]
    [InlineData("void", "Task.WhenAll((Task[])[.. new[] { After(route, Task.Delay(1)) }]).Wait();", false)]
    [InlineData("void", "_ = Task.WaitAll([After(route, new TaskCompletionSource().Task)], 0);", true)]
    [InlineData("void", "var pending = After(route, Task.Delay(1)); var joined = Task.WhenAll(new Task[] { pending, Task.CompletedTask }); joined.Wait();", false)]
    [InlineData("void", "var pending = new[] { After(route, Task.Delay(1)) }; Task.WhenAll(pending).Wait();", false)]
    [InlineData("void", "var pending = new[] { After(route, new TaskCompletionSource().Task) }; pending[0] = Task.CompletedTask; Task.WhenAll(pending).Wait();", true)]
    [InlineData("void", "var pending = new[] { After(route, new TaskCompletionSource().Task) }; Array.Clear(pending); Task.WhenAll(pending).Wait();", true)]
    [InlineData("void", "Task.WhenAll((ReadOnlySpan<Task>)[Task.WhenAll(After(route, Task.Delay(1))), Task.CompletedTask]).Wait();", false)]
    [InlineData("void", "Join(route, Task.Delay(1)).Wait();", false)]
    [InlineData("void", "JoinAsync(route, Task.Delay(1)).Wait();", false)]
    [InlineData("void", "ForwardSuppressingFailure(route).Wait();", true)]
    [InlineData("void", "ForwardWithForcedYield(route).Wait();", false)]
    [InlineData("void", "_ = Task.WhenAll(After(route, new TaskCompletionSource().Task));", true)]
    [InlineData("void", "Task.WhenAll(After(route, new TaskCompletionSource().Task)).Wait(0);", true)]
    [InlineData("void", "Task.WhenAny(After(route, new TaskCompletionSource().Task), Task.CompletedTask).Wait();", true)]
    [InlineData("void", "WhenAll(After(route, new TaskCompletionSource().Task)).Wait(); static Task WhenAll(Task task) => Task.CompletedTask;", true)]
    [InlineData("void", "var pending = ForwardLocal(route, Task.Delay(1)); pending.Wait();", false)]
    [InlineData("void", "After(route, new TaskCompletionSource().Task).Wait(0);", true)]
    [InlineData("void", "_ = After(route, new TaskCompletionSource().Task); Wait(); static void Wait() { }", true)]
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
    [InlineData("void", "_ = AuthorizeWhileUsing(route, Task.CompletedTask);", false)]
    [InlineData("void", "_ = AuthorizeWhileUsing(route, new TaskCompletionSource().Task);", true)]
    [InlineData("void", "_ = PolicyBeforeDisposal(route);", false)]
    [InlineData("void", "_ = PolicyAfterDisposal(route);", true)]
    [InlineData("void", "_ = PolicyAfterInitialization(route, new TaskCompletionSource().Task);", true)]
    [InlineData("async void", "route.RequireAuthorization(); await using var resource = new OpaqueMapping();", false)]
    [InlineData("async void", "route.RequireAuthorization(); await foreach (var item in OpaqueItems()) { }", false)]
    [InlineData("async void", "var gate = Task.CompletedTask; gate = Task.Delay(1); await gate; route.RequireAuthorization();", true)]
    [InlineData("async void", "await OpaqueMapping.CompletedTask; route.RequireAuthorization();", true)]
    [InlineData("async void", "await OpaqueMapping.FromResult(1); route.RequireAuthorization();", true)]
    [InlineData("void", "_ = BeforeUnlessFaulted(route, true);", true)]
    [InlineData("void", "_ = BeforeUnlessFaulted(route, false);", false)]
    [InlineData("void", "_ = BeforeUnlessFaulted(route, Environment.TickCount > 0);", true)]
    [InlineData("void", "_ = BeforeUnlessFaulted(route, true); route.AllowAnonymous();", false)]
    [InlineData("void", "_ = BeforeUnlessFaultedExpression(route, true);", true)]
    [InlineData("void", "_ = BeforeUnlessFaultedExpression(route, false);", false)]
    [InlineData("void", "_ = RecoverBeforePolicy(route, true);", false)]
    [InlineData("void", "_ = FilterBeforePolicy(route, true);", true)]
    [InlineData("void", "_ = TypedCatchBeforePolicy(route, true);", true)]
    [InlineData("void", "_ = FaultInCondition(route, true);", true)]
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

            private static async ValueTask ValueTaskPolicy(RouteHandlerBuilder route)
            {
                await Task.Delay(1);
                route.RequireAuthorization();
            }

            private static async ValueTask<int> ValueTaskResultPolicy(RouteHandlerBuilder route)
            {
                await Task.Delay(1);
                route.RequireAuthorization();
                return 1;
            }

            private static async Task AuthorizeWhileUsing(RouteHandlerBuilder route, Task ready)
            {
                await using (new OpaqueMapping())
                {
                    await ready;
                    route.RequireAuthorization();
                }
            }

            private static async Task PolicyBeforeDisposal(RouteHandlerBuilder route)
            {
                await using var resource = new OpaqueMapping();
                route.RequireAuthorization();
            }

            private static async Task PolicyAfterDisposal(RouteHandlerBuilder route)
            {
                {
                    await using var resource = new OpaqueMapping();
                }

                route.RequireAuthorization();
            }

            private static async Task PolicyAfterInitialization(RouteHandlerBuilder route, Task ready)
            {
                await using var resource = await OpenAsync(ready);
                route.RequireAuthorization();
            }

            private static Task<Task> UnrelatedTask(Task started) => Task.FromResult(Task.CompletedTask);

            private static async Task<OpaqueMapping> OpenAsync(Task ready)
            {
                await ready;
                return new OpaqueMapping();
            }

            private static async Task AfterConfiguredCompletion(RouteHandlerBuilder route, ConfigureAwaitOptions options)
            {
                await Task.CompletedTask.ConfigureAwait(options);
                route.RequireAuthorization();
            }

            private static async Task AfterOptionalWait(RouteHandlerBuilder route, bool wait)
            {
                if (wait) await Task.Delay(1);
                route.RequireAuthorization();
            }

            private static async Task AfterOptionalLoopWait(RouteHandlerBuilder route, bool wait)
            {
                while (wait)
                {
                    await Task.Delay(1);
                    break;
                }

                route.RequireAuthorization();
            }

            private static async Task AfterOptionalDoWait(RouteHandlerBuilder route, bool skip)
            {
                do
                {
                    if (skip) break;
                    await Task.Delay(1);
                }
                while (false);

                route.RequireAuthorization();
            }

            private static async Task<int> AfterWithResult(RouteHandlerBuilder route, Task ready)
            {
                await ready;
                route.RequireAuthorization();
                return 1;
            }

            private static async Task Before(RouteHandlerBuilder route, Task ready)
            {
                route.RequireAuthorization();
                await ready;
            }

            private static async Task BeforeUnlessFaulted(RouteHandlerBuilder route, bool fail)
            {
                if (fail) throw new InvalidOperationException();
                route.RequireAuthorization();
                await Task.CompletedTask;
            }

            private static async Task BeforeUnlessFaultedExpression(RouteHandlerBuilder route, bool fail)
            {
                _ = fail ? throw new InvalidOperationException() : 0;
                route.RequireAuthorization();
                await Task.CompletedTask;
            }

            private static async Task RecoverBeforePolicy(RouteHandlerBuilder route, bool fail)
            {
                try { if (fail) throw new InvalidOperationException(); }
                catch { }
                route.RequireAuthorization();
                await Task.CompletedTask;
            }

            private static async Task FilterBeforePolicy(RouteHandlerBuilder route, bool fail)
            {
                try { if (fail) throw new InvalidOperationException(); }
                catch when (Environment.TickCount > 0) { }
                route.RequireAuthorization();
                await Task.CompletedTask;
            }

            private static async Task TypedCatchBeforePolicy(RouteHandlerBuilder route, bool fail)
            {
                try { if (fail) throw new InvalidOperationException(); }
                catch (ArgumentException) { }
                route.RequireAuthorization();
                await Task.CompletedTask;
            }

            private static async Task FaultInCondition(RouteHandlerBuilder route, bool fail)
            {
                if (fail ? throw new InvalidOperationException() : false) route.AllowAnonymous();
                route.RequireAuthorization();
                await Task.CompletedTask;
            }

            private static async Task Outer(RouteHandlerBuilder route, Task ready) => await After(route, ready);

            private static async Task OuterBefore(RouteHandlerBuilder route, Task ready) => await Before(route, ready);

            private static Task Join(RouteHandlerBuilder route, Task ready) => Task.WhenAll(After(route, ready));

            private static async Task JoinAsync(RouteHandlerBuilder route, Task ready) => await Task.WhenAll(After(route, ready));

            private static async Task ForwardSuppressingFailure(RouteHandlerBuilder route) =>
                await After(route, Task.FromException(new InvalidOperationException())).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            private static async Task ForwardWithForcedYield(RouteHandlerBuilder route) =>
                await After(route, Task.Delay(1)).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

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

            private static extern System.Collections.Generic.IAsyncEnumerable<int> OpaqueItems();

            private sealed class OpaqueMapping : IAsyncDisposable
            {
                public int Result => 0;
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
    [InlineData("if (Environment.TickCount > 0) throw new InvalidOperationException(); var route = builder.MapGet(builder.Route, TypedResults.NoContent); route.RequireAuthorization(); await gate;", false)]
    [InlineData("try { var route = builder.MapGet(builder.Route, TypedResults.NoContent); if (Environment.TickCount > 0) throw new InvalidOperationException(); route.RequireAuthorization(); } catch { } await gate;", true)]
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
