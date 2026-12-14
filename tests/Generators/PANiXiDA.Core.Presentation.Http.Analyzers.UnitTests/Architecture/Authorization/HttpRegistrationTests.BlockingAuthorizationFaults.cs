using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Observing a faulted task can bypass authorization in a synchronous helper")]
    [InlineData("FailAsync().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("var pending = FailAsync(); pending.ConfigureAwait(false).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("_ = FailAsync();", "InvalidOperationException", false)]
    [InlineData("_ = FailWithResultAsync().Result;", "AggregateException", true)]
    [InlineData("_ = FailValueAsync().Result;", "InvalidOperationException", true)]
    [InlineData("_ = FailValueAsync().Result;", "AggregateException", false)]
    [InlineData("FailAsync().Wait();", "AggregateException", true)]
    [InlineData("FailAsync().Wait();", "InvalidOperationException", false)]
    [InlineData("Task.WaitAll([FailAsync()]);", "AggregateException", true)]
    [InlineData("Task.WhenAll(FailAsync(), Task.CompletedTask).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("try { FailAsync().GetAwaiter().GetResult(); } catch (InvalidOperationException) { }", "InvalidOperationException", false)]
    [InlineData("ForwardFailure().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("AwaitFailure().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.FromException(new InvalidOperationException()).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.FromException(exception: new InvalidOperationException()).GetAwaiter().GetResult();", "ArgumentException", false)]
    [InlineData("Task.FromException(new InvalidOperationException()).Wait();", "AggregateException", true)]
    [InlineData("_ = Task.FromException<int>(new InvalidOperationException()).Result;", "AggregateException", true)]
    [InlineData("_ = ValueTask.FromException<int>(new InvalidOperationException()).Result;", "InvalidOperationException", true)]
    [InlineData("_ = Task.FromException(new InvalidOperationException());", "InvalidOperationException", false)]
    [InlineData("Task.FromException(null!).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("FakeFactory.FromException(new InvalidOperationException()).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.FromCanceled(new CancellationToken(true)).GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("Task.FromCanceled(new CancellationToken(true)).Wait();", "AggregateException", true)]
    [InlineData("Task.FromCanceled(new CancellationToken(true)).Wait();", "OperationCanceledException", false)]
    [InlineData("_ = Task.FromCanceled<int>(new CancellationToken(true)).Result;", "AggregateException", true)]
    [InlineData("_ = ValueTask.FromCanceled<int>(new CancellationToken(true)).Result;", "TaskCanceledException", true)]
    [InlineData("_ = ValueTask.FromCanceled(new CancellationToken(true));", "OperationCanceledException", false)]
    [InlineData("ValueTask.FromCanceled(default).GetAwaiter().GetResult();", "OperationCanceledException", false)]
    [InlineData("Task.FromCanceled(new CancellationToken()).GetAwaiter().GetResult();", "OperationCanceledException", false)]
    [InlineData("Task.FromCanceled(new CancellationToken(false)).GetAwaiter().GetResult();", "OperationCanceledException", false)]
    [InlineData("Task.FromCanceled(CancellationToken.None).GetAwaiter().GetResult();", "OperationCanceledException", false)]
    [InlineData("Task.FromCanceled(new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("Task.FromCanceled(FakeFactory.None).GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("Task.FromCanceled(FakeFactory.CanceledToken).GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("Task.FromCanceled(FakeFactory.GetCanceledToken()).GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("Choose(true).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Choose(false).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Choose(Environment.TickCount > 0).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("ChooseBySwitch(1).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("ChooseBySwitch(2).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("ChooseFallback(null).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("new ValueTask(Task.FromException(new InvalidOperationException())).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("_ = new ValueTask<int>(task: Task.FromException<int>(new InvalidOperationException())).Result;", "InvalidOperationException", true)]
    [InlineData("_ = new ValueTask<Task>(result: Task.FromException(new InvalidOperationException())).Result;", "InvalidOperationException", false)]
    [InlineData("new ValueTask(Task.CompletedTask).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("ValueTask.FromException(new InvalidOperationException()).AsTask().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("_ = ValueTask.FromException<int>(new InvalidOperationException()).AsTask().Result;", "AggregateException", true)]
    [InlineData("ValueTask.FromCanceled(new CancellationToken(true)).AsTask().GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("ValueTask.CompletedTask.AsTask().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new FakeAwaitable().AsTask().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("var pending = new Task(() => { }); pending.RunSynchronously(); pending.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("FailedObservation.GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CompletedObservation.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new TaskObservation()[fail: true].GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("new TaskObservation()[fail: false].GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("RecursiveObservation.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.FromResult(Task.FromException(new InvalidOperationException())).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("TaskExtensions.Unwrap(Task.FromResult(Task.FromException<int>(new InvalidOperationException()))).Wait();", "AggregateException", true)]
    [InlineData("Task.FromException<Task>(new InvalidOperationException()).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("_ = Task.FromResult(Task.FromException(new InvalidOperationException())).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.FromResult(Task.FromResult(Task.FromException(new InvalidOperationException()))).Unwrap().Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("new ValueTask<Task>(result: FailAsync()).AsTask().Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("ValueTask.FromResult(FailAsync()).AsTask().Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("NestedTask(true).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("NestedTask(false).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("NestedTaskAsync(true).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("NestedTaskAsync(false).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("FakeFactory.Unwrap(Task.FromResult(FailAsync())).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("FakeFactory.FromResult(FailAsync()).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("var task = new Task<Task>(() => Task.CompletedTask); task.RunSynchronously(); task.Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new ValueTask<Task>(task: Task.FromResult(FailAsync())).AsTask().Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.FromException(new InvalidOperationException()).WaitAsync(CancellationToken.None).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("_ = Task.FromException<int>(new InvalidOperationException()).WaitAsync(TimeSpan.Zero).Result;", "AggregateException", true)]
    [InlineData("Task.FromException(new InvalidOperationException()).WaitAsync(new CancellationToken(true)).GetAwaiter().GetResult();", "TaskCanceledException", false)]
    [InlineData("Task.CompletedTask.WaitAsync(CancellationToken.None).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new TaskCompletionSource().Task.WaitAsync(new CancellationToken(true)).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("new TaskCompletionSource().Task.WaitAsync(Timeout.InfiniteTimeSpan, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("new TaskCompletionSource().Task.WaitAsync(TimeSpan.Zero).GetAwaiter().GetResult();", "TimeoutException", true)]
    [InlineData("new TaskCompletionSource().Task.WaitAsync(Timeout.InfiniteTimeSpan, new CancellationToken(true)).GetAwaiter().GetResult();", "TimeoutException", false)]
    [InlineData("FailAsync().WaitAsync(TimeSpan.Zero).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("FailAsync().WaitAsync(CancellationToken.None).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Choose(false).WaitAsync(CancellationToken.None).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("ConditionalWait(false, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult();", "TaskCanceledException", false)]
    [InlineData("ConditionalWait(true, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("ConditionalWait(Environment.TickCount > 0, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult();", "TaskCanceledException", false)]
    [InlineData("MixedWait(Environment.TickCount > 0, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("Task.FromCanceled(new CancellationToken(true)).WaitAsync(CancellationToken.None).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("new FakeAwaitable().WaitAsync(CancellationToken.None).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.Run((Action)FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.Factory.StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task<int>.Factory.StartNew(() => throw new InvalidOperationException()).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("_ = Task.Factory.StartNew(FailAsync).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.Factory.StartNew(FailAsync).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("new TaskFactory(new CancellationToken(true)).StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new TaskFactory(new CancellationToken(true)).StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("Task.Factory.StartNew((Action)FailScheduled, new CancellationToken(true)).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new TaskFactory().StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("new TaskFactory(TaskScheduler.Default).StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CreateFactory.StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("OtherFactory.Factory.StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("StartNew(state: null, fail: false);", "InvalidOperationException", false)]
    [InlineData("FailByState(state: null);", "InvalidOperationException", true)]
    [InlineData("GetFactory().StartNew((Action)FailScheduled).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("""Task.Factory.StartNew(state: "ready", action: FailByState).GetAwaiter().GetResult();""", "InvalidOperationException", false)]
    [InlineData("Task.Factory.StartNew(state: null, action: FailByState).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CheckDisposalAsync(true).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CheckDisposalAsync(false).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("CheckReturnedDisposalAsync().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CheckDeclaredDisposalAsync().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CheckPatternDisposalAsync().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("CheckInterfaceOnlyDisposalAsync().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CheckNullDisposalAsync().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("CheckVirtualDisposalAsync().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("CheckHiddenDisposalAsync().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("EnumerateWithAcquisitionFault().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("EnumerateWithAdvanceFault().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("EnumerateWithCleanupFault().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("EnumerateWithCurrentFault().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("EnumerateNoValues().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.Run(action: () => FailScheduled()).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.Run(FailAsync).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.Run(() => Choose(true)).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.Run(() => Choose(false)).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.Run<Task>(() => FailAsync()).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.Run<Task>(() => FailAsync()).Unwrap().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.Run((Action)FailScheduled, new CancellationToken(true)).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.Run(cancellationToken: new CancellationToken(true), action: FailScheduled).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("Task.Run((Action)FailScheduled, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Func<Task> actions = FailAsync; actions += () => Task.CompletedTask; Task.Run(actions).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Action actions = FailScheduled; actions += () => { }; Task.Run(actions).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.Run((Action)FailScheduledAsyncVoid).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("_ = Task.Run((Action)FailScheduled);", "InvalidOperationException", false)]
    [InlineData("FakeFactory.Run(FailScheduled).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("ObserveConfigured(ConfigureAwaitOptions.None);", "InvalidOperationException", true)]
    [InlineData("ObserveConfigured(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.ForceYielding);", "InvalidOperationException", true)]
    [InlineData("ObserveConfigured(ConfigureAwaitOptions.SuppressThrowing);", "InvalidOperationException", false)]
    [InlineData("ObserveConfigured(FakeFactory.Options);", "InvalidOperationException", false)]
    [InlineData("ObserveAwaitConfigured(ConfigureAwaitOptions.None).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("ObserveAwaitConfigured(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.Delay(Timeout.Infinite, new CancellationToken(true)).GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("Task.Delay(cancellationToken: new CancellationToken(true), millisecondsDelay: Timeout.Infinite).Wait();", "AggregateException", true)]
    [InlineData("Task.Delay(Timeout.Infinite, new CancellationToken(true)).Wait();", "OperationCanceledException", false)]
    [InlineData("Task.Delay(TimeSpan.Zero, new CancellationToken(true)).GetAwaiter().GetResult();", "TaskCanceledException", true)]
    [InlineData("Task.Delay(0, new CancellationToken(false)).GetAwaiter().GetResult();", "OperationCanceledException", false)]
    [InlineData("Task.Delay(-2, new CancellationToken(true)).GetAwaiter().GetResult();", "OperationCanceledException", false)]
    [InlineData("Task.Delay(Environment.TickCount, new CancellationToken(true)).GetAwaiter().GetResult();", "OperationCanceledException", true)]
    [InlineData("Task.Delay(Timeout.Infinite, new CancellationToken(true)).WaitAsync(TimeSpan.Zero).GetAwaiter().GetResult();", "TimeoutException", false)]
    [InlineData("Task.WhenAll(Array.Empty<Task>()).WaitAsync(Timeout.InfiniteTimeSpan).GetAwaiter().GetResult();", "TimeoutException", false)]
    [InlineData("FakeFactory.Delay(Timeout.Infinite, new CancellationToken(true)).GetAwaiter().GetResult();", "OperationCanceledException", false)]
    [InlineData("StoredTasks.Failure.GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("StoredTasks.Alias.Wait();", "AggregateException", true)]
    [InlineData("StoredTasks.Reassigned.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("StoredTasks.Mutable.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("StoredTasks.Uninitialized.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new StoredTaskInstance().Failure.GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("new StoredTaskInput(false).Failure.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new StoredTaskReset().Failure.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new StoredTaskInit { Replacement = Task.CompletedTask }.Failure.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("new StoredTaskInitRead { Control = true }.Failure.GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("RecursiveTasksFields.First.GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.WhenAll(FailedTasks).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.WhenAll(CompletedTaskArray).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.WaitAll(FailedTasks);", "AggregateException", true)]
    [InlineData("Task.WhenAll(JoinFailedTasks()).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.WhenAll(MutatedTasks).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.WhenAll(EscapedTasks).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.WhenAll(AccessibleTasks).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.WhenAll(StoredArrayAlias).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("Task.WhenAll(RecursiveArray).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("NestedTaskArrays.Join().GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("new TaskArrayOwner().Join().GetAwaiter().GetResult();", "InvalidOperationException", false)]
    public Task AuthorizationAfterBlockingAsyncFault(string observation, string caught, bool missing) =>
        AssertAuthorizationAfterBlockingFault(observation, caught, missing);

    private static async Task AssertAuthorizationAfterBlockingFault(string observation, string caught, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route);
                }
                catch ({{caught}}) { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                {{observation}}
                route.RequireAuthorization();
            }

            private static extern TaskFactory GetFactory();

            private static TaskFactory CreateFactory => new();

            private static class OtherFactory
            {
                internal static TaskFactory Factory => new();
            }

            private static void StartNew(object? state, bool fail)
            {
                if (fail) throw new InvalidOperationException();
            }

            private static void FailByState(object? state)
            {
                switch (state)
                {
                    case null: throw new InvalidOperationException();
                }
            }

            private static async Task FailAsync()
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private static async Task<int> FailWithResultAsync()
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private static Task ForwardFailure() => FailAsync();

            private static async Task AwaitFailure() => await FailAsync();

            private static async ValueTask<int> FailValueAsync()
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private static Task Choose(bool fail) => fail ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;

            private static Task ChooseBySwitch(int code) => code switch
            {
                1 => Task.FromException(new InvalidOperationException()),
                _ => Task.CompletedTask
            };

            private static Task ConditionalWait(bool fail, CancellationToken token) =>
                (fail ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask).WaitAsync(token);

            private static Task MixedWait(bool pending, CancellationToken token) =>
                (pending ? new TaskCompletionSource().Task : Task.CompletedTask).WaitAsync(token);

            private static Task ChooseFallback(Task? task) => task ?? Task.FromException(new InvalidOperationException());

            private static Task JoinBoundTasks(Task[] tasks) => Task.WhenAll(tasks);

            private static Task ForwardBoundTasks(Task[] tasks) => JoinBoundTasks(tasks);

            private static Task JoinBoundSpread(Task[] tasks) => Task.WhenAll((Task[])[.. tasks]);

            private static void PollBoundTasks(Task[] tasks) => Task.WaitAll(tasks, millisecondsTimeout: 0);

            private static Task JoinConditionalTasks(bool fail) => Task.WhenAll(
                fail ? new[] { Task.FromException(new InvalidOperationException()) } : Array.Empty<Task>());

            private static Task JoinSwitchTasks(int code) => Task.WhenAll(code switch
            {
                1 => new[] { FailAsync() },
                _ => Array.Empty<Task>()
            });

            private static Task<Task> NestedTask(bool fail) => Task.FromResult(Choose(fail));

            private static async Task<Task> NestedTaskAsync(bool fail)
            {
                await Task.CompletedTask;
                return Choose(fail);
            }

            private static void ObserveConfigured(ConfigureAwaitOptions options) =>
                Task.FromException(new InvalidOperationException()).ConfigureAwait(options).GetAwaiter().GetResult();

            private static async Task ObserveAwaitConfigured(ConfigureAwaitOptions options) =>
                await Task.FromException(new InvalidOperationException()).ConfigureAwait(options);

            private static void FailScheduled() => throw new InvalidOperationException();

            private static async void FailScheduledAsyncVoid() => await FailAsync();

            {{ObservedTaskFieldFixtures}}
            {{ObservedTaskCollectionFieldFixtures}}
            {{AsyncDisposalFixtures}}
            {{AsyncEnumerationFixtures}}

            private static Task FailedObservation => Choose(true);

            private static Task CompletedObservation => Task.CompletedTask;

            private static Task RecursiveObservation => ForwardedObservation;

            private static Task ForwardedObservation => RecursiveObservation;

            private sealed class TaskObservation
            {
                public Task this[bool fail] => Choose(fail);
            }

            private static Task[] CreateFaultedTasks() => [Task.FromException(new InvalidOperationException())];

            private static Task[] FaultedTasks => [Task.FromException(new InvalidOperationException())];

            private static Task[] CompletedTasks => [Task.CompletedTask];

            private static Task[] RecursiveCollection => ForwardedCollection;

            private static Task[] ForwardedCollection => RecursiveCollection;

            private sealed class TaskCollection
            {
                public Task[] this[bool fail] => CreateTasks(fail);
            }

            private static Task[] CreateTasks(bool fail) => fail ? [FailAsync()] : [Task.CompletedTask];

            private static Task[] ForwardTasks(bool fail) => CreateTasks(fail);

            private static Task[] RecursiveTasks() => ForwardRecursiveTasks();

            private static Task[] ForwardRecursiveTasks() => RecursiveTasks();

            private static Task JoinCoalescedTasks(Task[]? tasks) => Task.WhenAll(tasks ?? new[] { FailAsync() });

            private static Task JoinCoalescedSequence(System.Collections.Generic.IEnumerable<Task>? tasks) =>
                Task.WhenAll(tasks ?? new[] { FailAsync() });

            [System.Runtime.CompilerServices.CollectionBuilder(typeof(CustomTaskListBuilder), nameof(CustomTaskListBuilder.Build))]
            private sealed class CustomTaskList : System.Collections.Generic.List<Task>;

            private static class CustomTaskListBuilder
            {
                public static CustomTaskList Build(ReadOnlySpan<Task> values) => null!;
            }

            private static Task JoinConditionalSpread(bool fail) => Task.WhenAll((Task[])[.. (fail ? new[] { FailAsync() } : Array.Empty<Task>())]);

            private static void PollConditionalTasks(bool pending) =>
                Task.WaitAll(pending ? [FailAsync(), new TaskCompletionSource().Task] : [FailAsync()], millisecondsTimeout: 0);

            private static Task JoinChangedTasks(Task[] tasks)
            {
                tasks[0] = Task.CompletedTask;
                return Task.WhenAll(tasks);
            }

            private static Task JoinReassignedTasks(Task[] tasks)
            {
                tasks = [Task.CompletedTask];
                return Task.WhenAll(tasks);
            }

            private static class FakeFactory
            {
                internal static readonly TimeSpan Zero = TimeSpan.FromMilliseconds(1);
                internal static readonly TimeSpan InfiniteTimeSpan = TimeSpan.FromMilliseconds(1);
                internal static readonly TimeSpan ShortDelay = TimeSpan.FromMilliseconds(1);
                internal static Task[] tasks => [];
                internal static Task[] ReadSharedTasks() => tasks;
                internal static CancellationToken None => new(true);
                internal static ConfigureAwaitOptions Options => (ConfigureAwaitOptions)Environment.TickCount;
                internal static CancellationToken CanceledToken => new(true);

                internal static CancellationToken GetCanceledToken() => new(true);
                internal static Task FromException(Exception exception) => Task.CompletedTask;
                internal static Task Unwrap(Task<Task> task) => Task.CompletedTask;
                internal static Task Run(Action action) => Task.CompletedTask;
                internal static Task Delay(int delay, CancellationToken cancellationToken) => Task.CompletedTask;
                internal static Task<Task> FromResult(Task task) => Task.FromResult(Task.CompletedTask);
            }

            private sealed class FakeAwaitable
            {
                public Task AsTask() => Task.CompletedTask;

                public Task WaitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            }

            private sealed class PendingFixture
            {
                internal Task Task => new TaskCompletionSource().Task;
                internal Task WaitingTask => Task;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
