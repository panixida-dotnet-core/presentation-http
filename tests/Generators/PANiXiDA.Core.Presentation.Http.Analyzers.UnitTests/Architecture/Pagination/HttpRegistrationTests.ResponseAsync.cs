using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A response status after suspension requires the helper to be awaited")]
    [InlineData("_ = SetAfterAwait(context, new TaskCompletionSource().Task);", true)]
    [InlineData("_ = SetAfterOptionalWait(context, false);", false)]
    [InlineData("_ = SetAfterOptionalWait(context, true);", true)]
    [InlineData("_ = SetAfterOptionalWait(context, Environment.TickCount > 0);", true)]
    [InlineData("_ = SetAfterAwait(context, Task.CompletedTask);", false)]
    [InlineData("SetAfterAwait(context, Task.FromResult(1));", false)]
    [InlineData("var pending = SetAfterAwait(context, Task.CompletedTask);", false)]
    [InlineData("var gate = new TaskCompletionSource(); var done = new TaskCompletionSource(); _ = ResetAndSignal(context, gate.Task, done); context.Response.StatusCode = 404; gate.SetResult(); await done.Task;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var done = new TaskCompletionSource(); var pending = ResetAndSignal(context, gate.Task, done); gate.SetResult(); await pending; context.Response.StatusCode = 404;", false)]
    [InlineData("var gate = new TaskCompletionSource(); var done = new TaskCompletionSource(); var pending = ResetAndSignal(context, gate.Task, done); gate.SetResult(); await Task.WhenAll(pending); context.Response.StatusCode = 404;", false)]
    [InlineData("var pending = ResetLater(context, Task.CompletedTask); context.Response.StatusCode = 404;", false)]
    [InlineData("var gate = new TaskCompletionSource(); var done = new TaskCompletionSource(); _ = ResetAndSignal(new DefaultHttpContext(), gate.Task, done); context.Response.StatusCode = 404; gate.SetResult(); await done.Task;", false)]
    [InlineData("await Task.CompletedTask; _ = SetAfterAwait(context, new TaskCompletionSource().Task);", true)]
    [InlineData("_ = SetBeforeAwait(context, new TaskCompletionSource().Task);", false)]
    [InlineData("_ = SetBeforeDisposal(context);", false)]
    [InlineData("_ = SetInsideUsing(context);", false)]
    [InlineData("_ = SetAfterDisposal(context);", true)]
    [InlineData("_ = SetAfterResourceInitialization(context, new TaskCompletionSource().Task);", true)]
    [InlineData("await SetAfterAwait(context, Task.CompletedTask);", false)]
    [InlineData("await SetAfterAwait(context, Task.CompletedTask).ConfigureAwait(false);", false)]
    [InlineData("await SetAfterAwait(context, Task.Delay(1)).WaitAsync(CancellationToken.None);", false)]
    [InlineData("await SetViaValueTask(context, Task.Delay(1)).AsTask();", false)]
    [InlineData("SetViaValueTask(context, Task.Delay(1)).AsTask().GetAwaiter().GetResult();", false)]
    [InlineData("_ = SetViaValueTaskWithResult(context, Task.Delay(1)).AsTask().Result;", false)]
    [InlineData("await Task.WhenAll(SetViaValueTask(context, Task.Delay(1)).AsTask().WaitAsync(CancellationToken.None));", false)]
    [InlineData("await Task.FromResult(SetAfterAwait(context, Task.Delay(1))).Unwrap();", false)]
    [InlineData("var outer = Task.FromResult(SetAfterAwait(context, Task.Delay(1))); TaskExtensions.Unwrap(outer).GetAwaiter().GetResult();", false)]
    [InlineData("await Task.WhenAll(Task.FromResult(SetAfterAwait(context, Task.Delay(1))).Unwrap());", false)]
    [InlineData("await Task.FromResult(Task.FromResult(SetAfterAwait(context, Task.Delay(1)))).Unwrap().Unwrap();", false)]
    [InlineData("await Task.FromResult(Task.CompletedTask).Unwrap();", true)]
    [InlineData("await IndeterminateOuterTask.Unwrap();", true)]
    [InlineData("await OtherTaskConversion.Unwrap(Task.FromResult(SetAfterAwait(context, new TaskCompletionSource().Task)));", true)]
    [InlineData("_ = SetViaValueTask(context, new TaskCompletionSource().Task); await new OtherTaskConversion().AsTask();", true)]
    [InlineData("await SetAfterAwait(context, Task.Delay(1)).WaitAsync(Timeout.InfiniteTimeSpan).WaitAsync(CancellationToken.None).ConfigureAwait(false);", false)]
    [InlineData("var pending = SetAfterAwait(context, Task.Delay(1)).WaitAsync(CancellationToken.None); pending.GetAwaiter().GetResult();", false)]
    [InlineData("await ForwardWait(context, CancellationToken.None);", false)]
    [InlineData("await Task.WhenAll(SetAfterAwait(context, Task.Delay(1)).WaitAsync(CancellationToken.None), Task.CompletedTask);", false)]
    [InlineData("var pending = ResetLater(context, Task.Delay(1)); await Task.WhenAll(pending.WaitAsync(CancellationToken.None)); context.Response.StatusCode = 404;", false)]
    [InlineData("var source = new CancellationTokenSource(); source.Cancel(); try { await SetAfterAwait(context, new TaskCompletionSource().Task).WaitAsync(source.Token); } catch (OperationCanceledException) { }", true)]
    [InlineData("try { await SetAfterAwait(context, new TaskCompletionSource().Task).WaitAsync(TimeSpan.Zero); } catch (TimeoutException) { }", true)]
    [InlineData("SetAfterAwait(context, Task.Delay(1)).GetAwaiter().GetResult();", false)]
    [InlineData("_ = SetAfterAwaitWithResult(context, Task.Delay(1)).Result;", false)]
    [InlineData("var pending = SetAfterAwaitWithResult(context, new TaskCompletionSource().Task); _ = nameof(pending.Result);", true)]
    [InlineData("SetAfterAwait(context, Task.Delay(1)).ConfigureAwait(false).GetAwaiter().GetResult();", false)]
    [InlineData("var options = ConfigureAwaitOptions.ContinueOnCapturedContext; SetAfterAwait(context, Task.Delay(1)).ConfigureAwait(options).GetAwaiter().GetResult();", false)]
    [InlineData("await SetAfterAwait(context, Task.Delay(1)).ConfigureAwait(ConfigureAwaitOptions.None);", false)]
    [InlineData("await SetUnlessFaulted(context, true).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);", true)]
    [InlineData("await SetUnlessFaulted(context, true).ConfigureAwait(ConfigureAwaitOptions.ForceYielding | ConfigureAwaitOptions.SuppressThrowing);", true)]
    [InlineData("await SetUnlessFaulted(context, true).ConfigureAwait(GetAwaitOptions());", true)]
    [InlineData("var options = ConfigureAwaitOptions.None; options = GetAwaitOptions(); await SetUnlessFaulted(context, true).ConfigureAwait(options);", true)]
    [InlineData("var pending = Forward(context, Task.Delay(1)); pending.Wait();", false)]
    [InlineData("var pending = Forward(context, Task.Delay(1)); pending.Wait(Timeout.Infinite);", false)]
    [InlineData("var pending = SetAfterAwait(context, new TaskCompletionSource().Task); _ = pending.Wait(0);", true)]
    [InlineData("Task.WhenAll(SetAfterAwait(context, Task.Delay(1))).Wait();", false)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, Task.Delay(1)) }; Task.WaitAll(tasks);", false)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, Task.Delay(1)) }; await Task.WhenAll((Task[])[.. tasks]);", false)]
    [InlineData("await Task.WhenAll((Task[])[.. new Task[0], SetAfterAwait(context, Task.Delay(1))]);", false)]
    [InlineData("await Task.WhenAll((Task[])[SetAfterAwait(context, Task.Delay(1)), .. GetTasks(context)]);", true)]
    [InlineData("await Task.WhenAll(IndeterminateTask.IsCompleted ? new[] { SetAfterAwait(context, Task.Delay(1)) } : new Task[0]);", true)]
    [InlineData("await Task.WhenAll((Task[])[SetAfterAwait(context, Task.CompletedTask), .. new[] { new ConvertedTaskElement(context) }]);", true)]
    [InlineData("_ = Task.WaitAll([SetAfterAwait(context, new TaskCompletionSource().Task)], 0);", true)]
    [InlineData("_ = SetAfterAwait(context, new TaskCompletionSource().Task); WaitAll([Task.CompletedTask]); static void WaitAll(Task[] tasks) { }", true)]
    [InlineData("SetUnlessFaulted(context, true).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();", true)]
    [InlineData("_ = SetAfterAwait(context, new TaskCompletionSource().Task); new OpaqueObservation().GetAwaiter().GetResult();", true)]
    [InlineData("_ = SetAfterAwait(context, new TaskCompletionSource().Task); OpaqueObservation.Create().GetAwaiter().GetResult();", true)]
    [InlineData("var pending = SetAfterAwait(context, Task.CompletedTask); await pending;", false)]
    [InlineData("var pending = SetAfterAwait(context, Task.CompletedTask); await pending.ConfigureAwait(false);", false)]
    [InlineData("var pending = SetAfterAwait(context, new TaskCompletionSource().Task); if (Environment.TickCount > 0) await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); context.Response.StatusCode = 200; gate.SetResult(); await pending;", false)]
    [InlineData("var gate = new TaskCompletionSource<int>(); var pending = SetAfterAwait(context, gate.Task); context.Response.StatusCode = 200; gate.SetResult(1); await pending.ConfigureAwait(false);", false)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); gate.SetResult(); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); gate.SetResult(); await pending; context.Response.StatusCode = 200;", true)]
    [InlineData("var pending = SetAfterAwait(context, Task.CompletedTask); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var pending = SetBeforeAwait(context, Task.CompletedTask); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetBeforeAwait(context, gate.Task); context.Response.StatusCode = 200; gate.SetResult(); await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); context.Response.StatusCode = 200; if (usePage) { gate.SetResult(); } await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); gate.TrySetResult(); context.Response.StatusCode = 200; gate.SetResult(); await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); GC.KeepAlive(gate); gate.SetResult(); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); Action release = () => gate.SetResult(); release(); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); if (usePage) gate.SetResult(); context.Response.StatusCode = 200; if (!usePage) gate.SetResult(); await pending;", true)]
    [InlineData("var gate = GetGate(); var pending = SetAfterAwait(context, gate.Task); context.Response.StatusCode = 200; gate.SetResult(); await pending;", true)]
    [InlineData("var gate = new OtherGate(); var pending = SetAfterAwait(context, gate.Task); context.Response.StatusCode = 200; gate.SetResult(); await pending;", true)]
    [InlineData("var pending = SetAfterAwait(context, new TaskCompletionSource().Task); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = SetAfterAwait(context, gate.Task); await ResetAsync(context); gate.SetResult(); await pending; context.Response.StatusCode = 200;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = ResetLater(context, gate.Task); context.Response.StatusCode = 404; gate.SetResult(); await pending;", true)]
    [InlineData("var pending = SetSynchronously(context); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("await Forward(context, Task.CompletedTask);", false)]
    [InlineData("var pending = ForwardLocal(context, Task.CompletedTask); await pending.ConfigureAwait(false);", false)]
    [InlineData("await ReturnTask(SetAfterAwait(context, Task.Delay(1)));", false)]
    [InlineData("ReturnTask(SetAfterAwait(context, Task.Delay(1))).GetAwaiter().GetResult();", false)]
    [InlineData("await ReturnLocalTask(SetAfterAwait(context, Task.Delay(1)));", false)]
    [InlineData("await ReturnTask(ReturnTask(SetAfterAwait(context, Task.Delay(1))));", false)]
    [InlineData("await ConvertTask(SetViaValueTask(context, Task.Delay(1)));", false)]
    [InlineData("await ConvertTask(IndeterminateValueTask);", true)]
    [InlineData("await ReturnTask(Task.CompletedTask);", true)]
    [InlineData("await ReplaceTask(SetAfterAwait(context, new TaskCompletionSource().Task));", true)]
    [InlineData("await ReturnTaskWithReset(context, SetAfterAwait(context, Task.CompletedTask));", true)]
    [InlineData("context.Response.StatusCode = 404; await ReturnTask(ResetLater(context, Task.Delay(1)));", true)]
    [InlineData("await ForwardOther(context, new TaskCompletionSource().Task);", true)]
    [InlineData("await ForwardAfterReset(context, Task.CompletedTask);", true)]
    [InlineData("var pending = Forward(context, Task.CompletedTask); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = Forward(context, gate.Task); context.Response.StatusCode = 200; gate.SetResult(); await pending;", false)]
    [InlineData("Func<Task> first = () => SetAfterAwait(context, new TaskCompletionSource().Task); Func<Task> last = () => Task.CompletedTask; await (first + last)();", true)]
    [InlineData("Func<Task> first = () => Task.CompletedTask; Func<Task> last = () => SetAfterAwait(context, Task.CompletedTask); await (first + last)();", false)]
    [InlineData("var gate = new TaskCompletionSource(); var done = new TaskCompletionSource(); Func<Task> first = async () => { await gate.Task; context.Response.StatusCode = 200; done.SetResult(); }; Func<Task> last = () => SetAfterAwait(context, Task.CompletedTask); await (first + last)(); gate.SetResult(); await done.Task;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var done = new TaskCompletionSource(); Func<Task> first = async () => { await gate.Task; context.Response.StatusCode = 200; done.SetResult(); }; Func<Task> last = () => SetSynchronously(context); _ = (first + last)(); gate.SetResult(); await done.Task;", true)]
    [InlineData("var gate = new TaskCompletionSource(); var done = new TaskCompletionSource(); Func<Task> first = () => ResetAndSignal(context, gate.Task, done); Func<Task> last = () => SetSynchronously(context); _ = (first + last)(); gate.SetResult(); await done.Task;", true)]
    [InlineData("Func<Task> first = () => { context.Response.StatusCode = 200; return Task.CompletedTask; }; Func<Task> last = () => SetSynchronously(context); _ = (first + last)();", false)]
    [InlineData("Func<Task> first = async () => { await Task.CompletedTask; context.Response.StatusCode = 200; }; Func<Task> last = () => SetSynchronously(context); _ = (first + last)();", false)]
    [InlineData("_ = RunAsync(); static async Task RunAsync() { Create()(); await Task.CompletedTask; } static Action Create() => throw new InvalidOperationException();", true)]
    [InlineData("_ = RunAsync(); static async Task RunAsync() { Invoke(); await Task.CompletedTask; } static void Invoke() => Create()(); static Action Create() { throw new InvalidOperationException(); }", true)]
    [InlineData("await RunAsync(); static async Task RunAsync() { await Task.Delay(1); Create()(); } static Action Create() => throw new InvalidOperationException();", false)]
    [InlineData("try { await RunAsync(); } catch { } static async Task RunAsync() { await Task.Delay(1); Create()(); } static Action Create() => throw new InvalidOperationException();", true)]
    [InlineData("_ = ValidateAndReject(context, true);", true)]
    [InlineData("_ = ValidateAndReject(context, false);", false)]
    [InlineData("_ = ValidateAndReject(context, usePage);", true)]
    [InlineData("_ = ValidateAndRejectWithRecovery(context);", false)]
    [InlineData("_ = RejectBeforeValidation(context);", false)]
    [InlineData("_ = RejectAndThrowInSameHelper(context);", false)]
    [InlineData("_ = RejectAfterHandledValidation(context);", false)]
    [InlineData("_ = RejectAfterOpaqueValidation(context);", false)]
    [InlineData("_ = RejectAfterConstruction(context, true);", true)]
    [InlineData("_ = RejectAfterConstruction(context, false);", false)]
    [InlineData("_ = RejectAfterConstruction(context, usePage);", true)]
    [InlineData("_ = RejectAfterNestedConstruction(context);", true)]
    [InlineData("_ = RejectAfterInheritedConstruction(context);", true)]
    [InlineData("_ = RejectAfterPropertyRead(context);", true)]
    [InlineData("_ = RejectAfterPropertyWrite(context);", false)]
    [InlineData("_ = RejectAfterPropertyName(context);", false)]
    [InlineData("_ = RejectAfterSetter(context, true);", true)]
    [InlineData("_ = RejectAfterSetter(context, false);", false)]
    [InlineData("_ = RejectAfterSetter(context, usePage);", true)]
    [InlineData("await RejectAfterSetter(context, usePage);", false)]
    [InlineData("_ = RejectBeforeSetter(context);", false)]
    [InlineData("_ = RejectAfterCounterUpdate(context);", true)]
    [InlineData("_ = RejectBeforeCounterUpdate(context);", false)]
    [InlineData("_ = RejectAfterDeconstructionSetter(context, true);", true)]
    [InlineData("_ = RejectAfterDeconstructionSetter(context, false);", false)]
    [InlineData("_ = RejectAfterDeconstructionSetter(context, usePage);", true)]
    [InlineData("_ = RejectBeforeDeconstructionSetter(context);", false)]
    [InlineData("_ = RejectAfterConversion(context, true);", true)]
    [InlineData("_ = RejectAfterConversion(context, false);", false)]
    [InlineData("_ = RejectAfterConversion(context, usePage);", true)]
    [InlineData("_ = RejectBeforeConversion(context);", false)]
    [InlineData("_ = RejectAfterOperator(context, true);", true)]
    [InlineData("_ = RejectAfterOperator(context, false);", false)]
    [InlineData("_ = RejectAfterOperator(context, usePage);", true)]
    [InlineData("await RejectAfterConstruction(context, usePage);", false)]
    [InlineData("_ = RejectDespiteAsyncValidation(context);", false)]
    [InlineData("await ValidateAndReject(context, usePage);", false)]
    [InlineData("Func<Task> first = () => { context.Response.StatusCode = 200; return Task.CompletedTask; }; Func<Task> last = () => SetAfterAwait(context, Task.CompletedTask); await (first + last)();", false)]
    [InlineData("Func<Task> first = () => ResetLater(context, Task.Delay(1)); Func<Task> last = () => SetAfterAwait(context, Task.CompletedTask); await (first + last)();", true)]
    [InlineData("context.Response.StatusCode = 404; Func<Task> first = async () => { await Task.Delay(1); context.Response.StatusCode = 200; }; Func<Task> last = () => Task.CompletedTask; await (first + last)();", true)]
    [InlineData("var gate = new TaskCompletionSource(); var pending = ForwardReset(context, gate.Task); context.Response.StatusCode = 404; gate.SetResult(); await pending;", true)]
    [InlineData("_ = SetUnlessFaulted(context, true);", true)]
    [InlineData("_ = SetUnlessFaulted(context, false);", false)]
    [InlineData("await SetUnlessFaulted(context, Environment.TickCount > 0);", false)]
    [InlineData("var pending = SetUnlessFaulted(context, Environment.TickCount > 0); context.Response.StatusCode = 200; await pending;", true)]
    [InlineData("_ = SetOrThrow(context, Environment.TickCount > 0);", true)]
    [InlineData("_ = SetWithConditionalValue(context, true);", true)]
    [InlineData("_ = SetWithConditionalValue(context, false);", false)]
    [InlineData("_ = SetWithConditionalValue(context, Environment.TickCount > 0);", true)]
    [InlineData("await SetWithConditionalValue(context, Environment.TickCount > 0);", false)]
    [InlineData("await Task.WhenAll(SetAfterAwait(context, Task.CompletedTask));", false)]
    [InlineData("await Task.WhenAll((ReadOnlySpan<Task>)[SetAfterAwait(context, Task.CompletedTask)]);", false)]
    [InlineData("var joined = Task.WhenAll(new Task[] { SetAfterAwait(context, Task.CompletedTask), Task.CompletedTask }); await joined.ConfigureAwait(false);", false)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, Task.CompletedTask) }; await Task.WhenAll(tasks);", false)]
    [InlineData("Func<Task> callback = async () => { await Task.Delay(1); context.Response.StatusCode = 404; }; var tasks = new[] { callback() }; await Task.WhenAll(tasks);", false)]
    [InlineData("Task[] tasks = [SetAfterAwait(context, Task.CompletedTask)]; await Task.WhenAll(tasks);", false)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, Task.CompletedTask) }; await Task.WhenAll((System.Collections.Generic.IEnumerable<Task>)tasks);", false)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, new TaskCompletionSource().Task) }; tasks[0] = Task.CompletedTask; await Task.WhenAll(tasks);", true)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, new TaskCompletionSource().Task) }; var alias = tasks; alias[0] = Task.CompletedTask; await Task.WhenAll(tasks);", true)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, new TaskCompletionSource().Task) }; tasks = [Task.CompletedTask]; await Task.WhenAll(tasks);", true)]
    [InlineData("Task[] tasks; tasks = [SetAfterAwait(context, new TaskCompletionSource().Task)]; await Task.WhenAll(tasks);", true)]
    [InlineData("for (Task[] tasks = [SetAfterAwait(context, new TaskCompletionSource().Task)]; true;) { await Task.WhenAll(tasks); break; }", true)]
    [InlineData("var tasks = new System.Collections.Generic.List<Task> { SetAfterAwait(context, new TaskCompletionSource().Task) }; await Task.WhenAll(tasks);", true)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, new TaskCompletionSource().Task) }; await Task.WhenAll(Replace(tasks)); await Task.WhenAll(tasks); static Task[] Replace(Task[] array) { array[0] = Task.CompletedTask; return array; }", true)]
    [InlineData("var tasks = new[] { SetAfterAwait(context, new TaskCompletionSource().Task) }; _ = (TaskArrayConversion)tasks; await Task.WhenAll(tasks);", true)]
    [InlineData("await Task.WhenAll(SetAfterAwait(context, Task.CompletedTask), ResetLater(context, Task.CompletedTask));", true)]
    [InlineData("var gate = new TaskCompletionSource(); await Task.WhenAll(Task.WhenAll(ResetLater(context, gate.Task)), SetAndRelease(context, gate));", true)]
    [InlineData("await Task.WhenAll(Task.WhenAll(SetAfterAwait(context, Task.CompletedTask)), Task.Delay(1));", false)]
    [InlineData("await Task.WhenAll(SetAfterAwait(context, Task.CompletedTask), SetAfterAwait(context, Task.CompletedTask));", false)]
    [InlineData("await Task.WhenAll(SetAfterAwait(context, Task.CompletedTask), Task.Delay(1));", false)]
    [InlineData("await Task.WhenAll(ResetThenReject(context, Task.CompletedTask), ResetThenReject(context, Task.CompletedTask));", false)]
    [InlineData("context.Response.StatusCode = 404; await Task.WhenAll(ResetLater(context, Task.CompletedTask));", true)]
    [InlineData("var gate = new TaskCompletionSource(); var joined = Task.WhenAll(ResetLater(context, gate.Task)); context.Response.StatusCode = 404; gate.SetResult(); await joined;", true)]
    [InlineData("await Task.WhenAll(new Task[] { });", true)]
    [InlineData("await Task.WhenAll(GetTasks(context));", true)]
    [InlineData("await Task.WhenAll(SetAfterAwait(context, Task.CompletedTask), IndeterminateTask);", true)]
    [InlineData("await Task.WhenAll(SetAfterAwait(context, Task.CompletedTask), OtherGate.CompletedTask);", true)]
    [InlineData("await Task.WhenAll((Task[])new TaskCollection(context));", true)]
    public async Task PaginationFromAsyncResponseSetter(string apply, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static async Task<IResult> Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{apply}}
                return Results.Empty;
            }

            private static async Task SetAfterAwait(HttpContext context, Task ready)
            {
                await ready;
                context.Response.StatusCode = 404;
            }

            private static async ValueTask SetViaValueTask(HttpContext context, Task ready)
            {
                await ready;
                context.Response.StatusCode = 404;
            }

            private static async ValueTask<int> SetViaValueTaskWithResult(HttpContext context, Task ready)
            {
                await ready;
                context.Response.StatusCode = 404;
                return 1;
            }

            private sealed class OtherTaskConversion
            {
                public Task AsTask() => Task.CompletedTask;

                public static Task Unwrap(Task<Task> task) => Task.CompletedTask;
            }

            private static extern Task<Task> IndeterminateOuterTask { get; }

            private static async Task SetAfterOptionalWait(HttpContext context, bool wait)
            {
                if (wait) await Task.Delay(1);
                context.Response.StatusCode = 404;
            }

            private static async Task<int> SetAfterAwaitWithResult(HttpContext context, Task ready)
            {
                await ready;
                context.Response.StatusCode = 404;
                return 1;
            }

            private static async Task SetBeforeAwait(HttpContext context, Task ready)
            {
                context.Response.StatusCode = 404;
                await ready;
            }

            private static async Task SetBeforeDisposal(HttpContext context)
            {
                await using var resource = new DeferredDisposal();
                context.Response.StatusCode = 404;
            }

            private static async Task SetInsideUsing(HttpContext context)
            {
                await using (new DeferredDisposal())
                {
                    context.Response.StatusCode = 404;
                }
            }

            private static async Task SetAfterDisposal(HttpContext context)
            {
                {
                    await using var resource = new DeferredDisposal();
                }

                context.Response.StatusCode = 404;
            }

            private static async Task SetAfterResourceInitialization(HttpContext context, Task ready)
            {
                await using var resource = await OpenResourceAsync(ready);
                context.Response.StatusCode = 404;
            }

            private static async Task<DeferredDisposal> OpenResourceAsync(Task ready)
            {
                await ready;
                return new DeferredDisposal();
            }

            private sealed class DeferredDisposal : IAsyncDisposable
            {
                public ValueTask DisposeAsync() => new(new TaskCompletionSource().Task);
            }

            private static Task Forward(HttpContext context, Task ready) => SetAfterAwait(context, ready);

            private static Task ReturnTask(Task pending) => pending;

            private static Task ReturnLocalTask(Task pending)
            {
                var local = pending;
                return local;
            }

            private static Task ConvertTask(ValueTask pending) => pending.AsTask();

            private static extern ValueTask IndeterminateValueTask { get; }

            private static Task ReplaceTask(Task pending)
            {
                pending = Task.CompletedTask;
                return pending;
            }

            private static Task ReturnTaskWithReset(HttpContext context, Task pending)
            {
                context.Response.StatusCode = 200;
                return pending;
            }

            private static Task ForwardWait(HttpContext context, CancellationToken token) => SetAfterAwait(context, Task.Delay(1)).WaitAsync(token);

            private static Task ForwardLocal(HttpContext context, Task ready)
            {
                var pending = Forward(context, ready);
                return pending;
            }

            private static Task ForwardOther(HttpContext context, Task ready)
            {
                _ = SetAfterAwait(context, ready);
                return Task.CompletedTask;
            }

            private static Task ForwardReset(HttpContext context, Task ready) => ResetLater(context, ready);

            private static async Task ResetThenReject(HttpContext context, Task ready)
            {
                await ready;
                context.Response.StatusCode = 200;
                context.Response.StatusCode = 404;
            }

            private static async Task SetUnlessFaulted(HttpContext context, bool skip)
            {
                if (skip) throw new InvalidOperationException();
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task SetOrThrow(HttpContext context, bool skip)
            {
                if (skip) throw new InvalidOperationException();
                else context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task SetWithConditionalValue(HttpContext context, bool fail)
            {
                context.Response.StatusCode = fail ? throw new InvalidOperationException() : 404;
                await Task.CompletedTask;
            }

            private static Task ForwardAfterReset(HttpContext context, Task ready)
            {
                var pending = SetAfterAwait(context, ready);
                context.Response.StatusCode = 200;
                return pending;
            }

            private static TaskCompletionSource GetGate() => new();

            private static extern ConfigureAwaitOptions GetAwaitOptions();

            private static Task[] GetTasks(HttpContext context) => [SetAfterAwait(context, Task.CompletedTask)];

            private static extern Task IndeterminateTask { get; }

            private sealed class TaskCollection(HttpContext context)
            {
                public static explicit operator Task[](TaskCollection collection) => collection.CreateTasks();

                private Task[] CreateTasks() => GetTasks(context);
            }

            private sealed class ConvertedTaskElement(HttpContext context)
            {
                private Task Reset() => ResetLater(context, Task.Delay(1));

                public static implicit operator Task(ConvertedTaskElement element) => element.Reset();
            }

            private sealed class TaskArrayConversion
            {
                public static explicit operator TaskArrayConversion(Task[] tasks)
                {
                    tasks[0] = Task.CompletedTask;
                    return new TaskArrayConversion();
                }
            }

            private static Task ResetAsync(HttpContext context)
            {
                context.Response.StatusCode = 200;
                return Task.CompletedTask;
            }

            private static async Task ResetLater(HttpContext context, Task ready)
            {
                await ready;
                context.Response.StatusCode = 200;
            }

            private static async Task ResetAndSignal(HttpContext context, Task ready, TaskCompletionSource done)
            {
                await ready;
                context.Response.StatusCode = 200;
                done.SetResult();
            }

            private static async Task ValidateAndReject(HttpContext context, bool fail)
            {
                RelayValidation(fail);
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task ValidateAndRejectWithRecovery(HttpContext context)
            {
                try { RelayValidation(true); }
                catch { }
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectBeforeValidation(HttpContext context)
            {
                context.Response.StatusCode = 404;
                RelayValidation(true);
                await Task.CompletedTask;
            }

            private static async Task RejectAndThrowInSameHelper(HttpContext context)
            {
                RejectAndThrow(context);
                await Task.CompletedTask;
            }

            private static void RejectAndThrow(HttpContext context)
            {
                context.Response.StatusCode = 404;
                throw new InvalidOperationException();
            }

            private static async Task RejectAfterHandledValidation(HttpContext context)
            {
                ValidateAndRecover();
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static void ValidateAndRecover()
            {
                try { throw new InvalidOperationException(); }
                catch { }
            }

            private static async Task RejectAfterOpaqueValidation(HttpContext context)
            {
                OpaqueValidation();
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static extern void OpaqueValidation();

            private static async Task RejectAfterConstruction(HttpContext context, bool fail)
            {
                _ = new Validator(fail);
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectAfterNestedConstruction(HttpContext context)
            {
                ConstructValidator();
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static void ConstructValidator() => _ = new Validator(true);

            private static async Task RejectAfterInheritedConstruction(HttpContext context)
            {
                _ = new InheritedValidator();
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectAfterPropertyRead(HttpContext context)
            {
                _ = Validation;
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectAfterPropertyWrite(HttpContext context)
            {
                Validation = true;
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectAfterPropertyName(HttpContext context)
            {
                _ = nameof(Validation);
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static bool Validation
            {
                get => throw new InvalidOperationException();
                set { }
            }

            private static bool FaultingSetter
            {
                set
                {
                    if (value) throw new InvalidOperationException();
                }
            }

            private static async Task RejectAfterSetter(HttpContext context, bool fail)
            {
                FaultingSetter = fail;
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectBeforeSetter(HttpContext context)
            {
                context.Response.StatusCode = 404;
                FaultingSetter = true;
                await Task.CompletedTask;
            }

            private static async Task RejectAfterCounterUpdate(HttpContext context)
            {
                Counter++;
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectBeforeCounterUpdate(HttpContext context)
            {
                context.Response.StatusCode = 404;
                Counter += 1;
                await Task.CompletedTask;
            }

            private static async Task RejectAfterDeconstructionSetter(HttpContext context, bool fail)
            {
                (FaultingSetter, _) = (fail, 0);
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectBeforeDeconstructionSetter(HttpContext context)
            {
                (FaultingSetter, _) = (true, context.Response.StatusCode = 404);
                await Task.CompletedTask;
            }

            private static async Task RejectAfterConversion(HttpContext context, bool fail)
            {
                ResponseValidation validation = fail;
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static async Task RejectBeforeConversion(HttpContext context)
            {
                context.Response.StatusCode = 404;
                ResponseValidation validation = true;
                await Task.CompletedTask;
            }

            private static async Task RejectAfterOperator(HttpContext context, bool fail)
            {
                _ = new ResponseValidation() + fail;
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private readonly struct ResponseValidation
            {
                public static implicit operator ResponseValidation(bool fail) => fail ? throw new InvalidOperationException() : new();

                public static ResponseValidation operator +(ResponseValidation value, bool fail) => fail ? throw new InvalidOperationException() : value;
            }

            private static int Counter
            {
                get => 0;
                set => throw new InvalidOperationException();
            }

            private class Validator
            {
                public Validator(bool fail = true)
                {
                    if (fail) throw new InvalidOperationException();
                }
            }

            private sealed class InheritedValidator : Validator
            {
                public InheritedValidator() { }
            }

            private static async Task RejectDespiteAsyncValidation(HttpContext context)
            {
                _ = ValidateAsync();
                context.Response.StatusCode = 404;
                await Task.CompletedTask;
            }

            private static void RelayValidation(bool fail) => Validate(fail);

            private static void Validate(bool fail)
            {
                if (fail) throw new InvalidOperationException();
            }

            private static async Task ValidateAsync()
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private static async Task SetAndRelease(HttpContext context, TaskCompletionSource gate)
            {
                await Task.CompletedTask;
                context.Response.StatusCode = 404;
                gate.SetResult();
            }

            private static Task SetSynchronously(HttpContext context)
            {
                context.Response.StatusCode = 404;
                return Task.CompletedTask;
            }

            private sealed class OtherGate
            {
                public static Task CompletedTask => IndeterminateTask;
                public Task Task => System.Threading.Tasks.Task.CompletedTask;
                public void SetResult() { }
            }

            private sealed class OpaqueObservation
            {
                public static OpaqueObservation Create() => new();
                public OpaqueObservation GetAwaiter() => this;
                public void GetResult() { }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }
}
