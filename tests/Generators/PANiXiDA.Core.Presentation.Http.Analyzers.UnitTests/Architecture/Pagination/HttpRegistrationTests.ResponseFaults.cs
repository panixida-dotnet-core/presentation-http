using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string RejectResponse = "context.Response.StatusCode = 404;";

    [Theory(DisplayName = "A nested fault can bypass a response write before an unobserved task completes")]
    [InlineData("Check(); " + RejectResponse, "try { Fail(); } catch { throw; }", true)]
    [InlineData("try { Check(); " + RejectResponse + " } catch { }", "Fail();", true)]
    [InlineData("try { Check(); } catch (ArgumentException) { } " + RejectResponse, "Fail();", true)]
    [InlineData("try { Check(); } catch (InvalidOperationException) { } " + RejectResponse, "Fail();", false)]
    [InlineData("try { Check(); " + RejectResponse + " } catch (InvalidOperationException) { }", "Fail();", true)]
    [InlineData("try { throw new InvalidOperationException(); } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("try { throw new InvalidOperationException(); } catch (Exception) { } " + RejectResponse, "", false)]
    [InlineData("try { throw new InvalidOperationException(); } catch (ArgumentException) { } " + RejectResponse, "", true)]
    [InlineData("var error = new InvalidOperationException(); try { throw error; } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("Check(); " + RejectResponse, "try { Fail(); } catch (InvalidOperationException) { }", false)]
    [InlineData("Check(); " + RejectResponse, "try { Fail(); } catch (ArgumentException) { }", true)]
    [InlineData("_ = new InitializerValidator(); " + RejectResponse, "", true)]
    [InlineData("try { _ = new InitializerValidator(); } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("_ = new SynthesizedValidator(); " + RejectResponse, "", true)]
    [InlineData("try { _ = new SynthesizedValidator(); } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("try { _ = new TypeInitializingValidator(); } catch (TypeInitializationException) { } " + RejectResponse, "", false)]
    [InlineData("try { _ = new TypeInitializingValidator(); } catch (InvalidOperationException) { } " + RejectResponse, "", true)]
    [InlineData("try { TypeInitializingValidator.Validate(); } catch (TypeInitializationException) { } " + RejectResponse, "", false)]
    [InlineData("try { TypeInitializingValidator.Validate(); } catch (InvalidOperationException) { } " + RejectResponse, "", true)]
    [InlineData("var (allowed, reason) = new Deconstructor(); " + RejectResponse, "", true)]
    [InlineData("try { var (allowed, reason) = new Deconstructor(); } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("(bool allowed, int reason) = new ConvertingDeconstructor(); " + RejectResponse, "", true)]
    [InlineData("try { (bool allowed, int reason) = new ConvertingDeconstructor(); } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("using (new DisposableValidator()) { } " + RejectResponse, "", true)]
    [InlineData("try { using (new DisposableValidator()) { } } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("foreach (var item in new EnumerationValidator()) { } " + RejectResponse, "", true)]
    [InlineData("try { foreach (var item in new EnumerationValidator()) { } } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("foreach (bool item in new StatusToken[] { new() }) { } " + RejectResponse, "", true)]
    [InlineData("foreach (bool item in new StatusToken[0]) { } " + RejectResponse, "", false)]
    [InlineData("try { Check(); } catch when (false) { } " + RejectResponse, "Fail();", true)]
    [InlineData("try { Fail(); } catch when (FailFilter()) { } catch { } " + RejectResponse, "", false)]
    [InlineData("Check(); " + RejectResponse, "try { Fail(); } catch { }", false)]
    [InlineData("_ = nameof(Check); " + RejectResponse, "Fail();", false)]
    [InlineData("try { Check(); } finally { " + RejectResponse + " }", "Fail();", false)]
    [InlineData("FailAsync().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("_ = FailAsync(); " + RejectResponse, "", false)]
    [InlineData("try { FailAsync().GetAwaiter().GetResult(); } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("try { FailAsync().Wait(); } catch (InvalidOperationException) { } " + RejectResponse, "", true)]
    [InlineData("try { FailAsync().Wait(); } catch (AggregateException) { } " + RejectResponse, "", false)]
    [InlineData("FailAsync().Wait(Timeout.Infinite); " + RejectResponse, "", true)]
    [InlineData("try { FailAsync().Wait(TimeSpan.Zero); } catch (AggregateException) { } " + RejectResponse, "", false)]
    [InlineData("new TaskCompletionSource().Task.Wait(new CancellationToken(true)); " + RejectResponse, "", true)]
    [InlineData("try { _ = FailValueAsync().Result; } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("_ = FailValueAsync().Result; " + RejectResponse, "", true)]
    [InlineData("Task.WaitAll([FailAsync()]); " + RejectResponse, "", true)]
    [InlineData("Task.WaitAll((Task[])[.. new[] { FailAsync() }]); " + RejectResponse, "", true)]
    [InlineData("try { Task.WhenAll((Task[])[.. new[] { FailAsync() }]).GetAwaiter().GetResult(); } catch (InvalidOperationException) { } " + RejectResponse, "", false)]
    [InlineData("ForwardBoundTasks([Choose(true)]).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("ForwardBoundTasks([Choose(false)]).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("JoinBoundSpread([FailAsync()]).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("JoinChangedTasks([FailAsync()]).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("var pending = Task.CompletedTask; pending = Task.CompletedTask; JoinBoundTasks([pending]).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("PollBoundTasks([FailAsync()]); " + RejectResponse, "", true)]
    [InlineData("PollBoundTasks([FailAsync(), new TaskCompletionSource().Task]); " + RejectResponse, "", false)]
    [InlineData("StoredTasks.Failure.GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("StoredTasks.Alias.Wait(); " + RejectResponse, "", true)]
    [InlineData("StoredTasks.Reassigned.GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("StoredTasks.Mutable.GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.Factory.StartNew((Action)Fail).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("_ = Task.Factory.StartNew(FailAsync).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("CheckDisposalAsync(true).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("CheckReturnedDisposalAsync().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("CheckSynchronousDisposalFaultAsync().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("CheckPatternDisposalAsync().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("CheckSafeAsyncDisposal().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("CheckVirtualDisposalAsync().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("EnumerateWithAcquisitionFault().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("EnumerateWithAdvanceFault().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("EnumerateNoValues().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("new StoredTaskInit { Replacement = Task.CompletedTask }.Failure.GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("RecursiveTasksFields.First.GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll(FailedTasks).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.WhenAll(CompletedTaskArray).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll(MutatedTasks).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll(RecursiveArray).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("FaultingCollection values = [1]; " + RejectResponse, "", true)]
    [InlineData("CompletedCollection values = [1]; " + RejectResponse, "", false)]
    [InlineData("Task.Delay(Timeout.Infinite, new CancellationToken(true)).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("try { Task.Delay(Timeout.Infinite, new CancellationToken(true)).GetAwaiter().GetResult(); } catch (OperationCanceledException) { } " + RejectResponse, "", false)]
    [InlineData("_ = Task.Delay(Timeout.Infinite, new CancellationToken(true)); " + RejectResponse, "", false)]
    [InlineData("ObserveConfigured(ConfigureAwaitOptions.None); " + RejectResponse, "", true)]
    [InlineData("ObserveConfigured(ConfigureAwaitOptions.SuppressThrowing); " + RejectResponse, "", false)]
    [InlineData("ObserveAwaitConfigured(ConfigureAwaitOptions.ForceYielding).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("ObserveAwaitConfigured(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.Run((Action)Fail).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.Run(FailAsync).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.Run(() => Choose(false)).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.Run<Task>(FailAsync).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.Run<Task>(FailAsync).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("_ = Task.Run((Action)Fail); " + RejectResponse, "", false)]
    [InlineData("Task.Run((Action)Fail, new CancellationToken(true)).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("try { Task.Run((Action)Fail, new CancellationToken(true)).GetAwaiter().GetResult(); } catch (TaskCanceledException) { } " + RejectResponse, "", false)]
    [InlineData("Task.Run((Action)Fail, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("try { Task.Run((Action)Fail, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult(); } catch (TaskCanceledException) { } " + RejectResponse, "", true)]
    [InlineData("Func<Task> actions = FailAsync; actions += () => Task.CompletedTask; Task.Run(actions).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Action actions = Fail; actions += () => { }; Task.Run(actions).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.FromException(new InvalidOperationException()).WaitAsync(CancellationToken.None).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("new TaskCompletionSource().Task.WaitAsync(TimeSpan.Zero).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("try { new TaskCompletionSource().Task.WaitAsync(TimeSpan.Zero).GetAwaiter().GetResult(); } catch (TimeoutException) { } " + RejectResponse, "", false)]
    [InlineData("Task.CompletedTask.WaitAsync(CancellationToken.None).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("ConditionalWait(false, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("ConditionalWait(true, new CancellationToken(Environment.TickCount > 0)).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("FailAsync().WaitAsync(CancellationToken.None).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("NestedTask(true).WaitAsync(CancellationToken.None).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.FromResult(FailAsync()).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("_ = Task.FromResult(FailAsync()).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.FromException<Task>(new InvalidOperationException()).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("NestedTask(true).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("NestedTask(false).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("NestedTaskAsync(true).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("NestedTaskAsync(false).Unwrap().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("FailedObservation.GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("CompletedObservation.GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("OpaqueObservation.GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("new TaskObservation()[fail: true].GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("new TaskObservation()[fail: false].GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("RecursiveObservation.GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll(FaultedTasks).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.WhenAll(CompletedTasks).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll(new TaskCollection()[fail: true]).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.WhenAll(new TaskCollection()[fail: false]).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll(RecursiveCollection).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll(ForwardTasks(true)).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.WhenAll(ForwardTasks(false)).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("Task.WhenAll((Task[])[.. ForwardTasks(true)]).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Task.WhenAll(RecursiveTasks()).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("JoinConditionalTasks(true).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("JoinConditionalTasks(false).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("JoinConditionalSpread(true).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("JoinConditionalSpread(false).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("ForwardFailure().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("ForwardFailure().GetAwaiter().GetResult(); " + RejectResponse, "", false, "Task.CompletedTask")]
    [InlineData("ForwardFailure(includeFailure: false).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("AwaitFailure().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("RecoverAsync().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("OpaqueTask().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("FailPartialAsync().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("_ = FailPartialAsync(); " + RejectResponse, "", false)]
    [InlineData("Task.FromException(new InvalidOperationException()).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("_ = ValueTask.FromException<int>(new InvalidOperationException()).Result; " + RejectResponse, "", true)]
    [InlineData("ValueTask.FromException(new InvalidOperationException()).AsTask().GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("try { _ = ValueTask.FromException<int>(new InvalidOperationException()).AsTask().Result; } catch (AggregateException) { } " + RejectResponse, "", false)]
    [InlineData("ValueTask.CompletedTask.AsTask().GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("_ = Task.FromException(new InvalidOperationException()); " + RejectResponse, "", false)]
    [InlineData("try { FailAsync().GetAwaiter().GetResult(); } catch when (recover) { } " + RejectResponse, "", false)]
    [InlineData("try { FailAsync().GetAwaiter().GetResult(); } catch when (!recover) { } " + RejectResponse, "", true)]
    [InlineData("try { FailAsync().GetAwaiter().GetResult(); } catch when (FailFilter() || recover) { } " + RejectResponse, "", true)]
    [InlineData("Choose(true).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("Choose(false).GetAwaiter().GetResult(); " + RejectResponse, "", false)]
    [InlineData("ChooseBySwitch(1).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("ChooseFallback(null).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("new ValueTask(Task.FromException(new InvalidOperationException())).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("_ = new ValueTask<int>(Task.FromException<int>(new InvalidOperationException())).Result; " + RejectResponse, "", true)]
    [InlineData("_ = new ValueTask<Task>(result: Task.FromException(new InvalidOperationException())).Result; " + RejectResponse, "", false)]
    [InlineData("Task.FromCanceled(new CancellationToken(true)).GetAwaiter().GetResult(); " + RejectResponse, "", true)]
    [InlineData("try { Task.FromCanceled(new CancellationToken(true)).GetAwaiter().GetResult(); } catch (OperationCanceledException) { } " + RejectResponse, "", false)]
    [InlineData("Action apply = Fail; apply += () => { " + RejectResponse + " }; apply();", "", true)]
    [InlineData("Action apply = Check; apply += () => { " + RejectResponse + " }; apply();", "", false)]
    [InlineData("Action apply = Check; apply += Check; apply();", "", true)]
    [InlineData("Action apply = async () => await FailAsync(); apply += () => { " + RejectResponse + " }; apply();", "", false)]
    [InlineData("Action apply = () => { " + RejectResponse + " }; apply += Fail; apply();", "", false)]
    [InlineData("Action apply = Fail; apply += () => { " + RejectResponse + " }; try { apply(); } catch (InvalidOperationException) { }", "", true)]
    [InlineData("Action apply = Fail; apply += () => { " + RejectResponse + " }; try { apply(); } catch (InvalidOperationException) { " + RejectResponse + " }", "", false)]
    public async Task PaginationChecksNestedResponseFaults(string writeStatus, string validate, bool hasDiagnostic, string forwardedTask = "FailAsync()")
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();

            private static async Task<IResult> Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, HttpContext context, bool usePage)
            {
                if (usePage)
                {
                    return TypedResults.Ok(Page());
                }

                _ = ApplyStatus(context, recover: true);
                await Task.CompletedTask;
                return Results.Empty;
            }

            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();

            private static async Task ApplyStatus(HttpContext context, bool recover)
            {
                {{writeStatus}}
                await Task.CompletedTask;
            }

            private static void Check()
            {
                {{validate}}
            }

            private static void Fail() => throw new InvalidOperationException();

            private static bool FailFilter() => throw new ArgumentException();

            private static async Task FailAsync()
            {
                await Task.CompletedTask;
                Fail();
            }

            private static Task ForwardFailure(bool includeFailure = true)
            {
                if (!includeFailure) return Task.CompletedTask;
                return {{forwardedTask}};
            }

            private static async Task AwaitFailure() => await FailAsync();

            private static Task RecoverAsync() => RecoveryImplementation();

            private static async Task RecoveryImplementation()
            {
                try { await FailAsync(); }
                catch (InvalidOperationException) { }
            }

            private static extern Task OpaqueTask();

            private static partial Task FailPartialAsync();

            private static async partial Task FailPartialAsync() => await FailAsync();

            private static Task Choose(bool fail) => fail ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;

            private static Task ChooseBySwitch(int code) => code switch
            {
                1 => Task.FromException(new InvalidOperationException()),
                _ => Task.CompletedTask
            };

            private static Task ChooseFallback(Task? task) => task ?? Task.FromException(new InvalidOperationException());

            private static Task JoinBoundTasks(Task[] tasks) => Task.WhenAll(tasks);

            private static Task ForwardBoundTasks(Task[] tasks) => JoinBoundTasks(tasks);

            private static Task JoinBoundSpread(Task[] tasks) => Task.WhenAll((Task[])[.. tasks]);

            private static void PollBoundTasks(Task[] tasks) => Task.WaitAll(tasks, millisecondsTimeout: 0);

            private static Task<Task> NestedTask(bool fail) => Task.FromResult(Choose(fail));

            private static async Task<Task> NestedTaskAsync(bool fail)
            {
                await Task.CompletedTask;
                return Choose(fail);
            }

            {{ObservedTaskFieldFixtures}}
            {{ObservedTaskCollectionFieldFixtures}}
            {{AsyncDisposalFixtures}}
            {{AsyncEnumerationFixtures}}

            {{CollectionBuilderFixtures}}

            private static Task FailedObservation => Choose(true);

            private static Task CompletedObservation => Task.CompletedTask;

            private static Task OpaqueObservation = Task.CompletedTask;

            private static Task RecursiveObservation => ForwardedObservation;

            private static Task ForwardedObservation => RecursiveObservation;

            private sealed class TaskObservation
            {
                public Task this[bool fail] => Choose(fail);
            }

            private static Task ConditionalWait(bool fail, CancellationToken token) =>
                (fail ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask).WaitAsync(token);

            private static void ObserveConfigured(ConfigureAwaitOptions options) =>
                Task.FromException(new InvalidOperationException()).ConfigureAwait(options).GetAwaiter().GetResult();

            private static async Task ObserveAwaitConfigured(ConfigureAwaitOptions options) =>
                await Task.FromException(new InvalidOperationException()).ConfigureAwait(options);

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

            private static Task JoinConditionalTasks(bool fail) => Task.WhenAll(fail ? new[] { FailAsync() } : Array.Empty<Task>());

            private static Task JoinConditionalSpread(bool fail) => Task.WhenAll((Task[])[.. (fail ? new[] { FailAsync() } : Array.Empty<Task>())]);

            private static Task JoinChangedTasks(Task[] tasks)
            {
                tasks[0] = Task.CompletedTask;
                return Task.WhenAll(tasks);
            }

            private static async ValueTask<int> FailValueAsync()
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private sealed class InitializerValidator
            {
                private readonly int code = FailConstruction();
                public InitializerValidator() { }
            }

            private static int FailConstruction() => throw new InvalidOperationException();

            private sealed class SynthesizedValidator
            {
                private readonly int code = FailConstruction();
            }

            private sealed class TypeInitializingValidator
            {
                static TypeInitializingValidator() => throw new InvalidOperationException();
                public TypeInitializingValidator() { }
                public static void Validate() { }
            }

            private sealed class Deconstructor
            {
                public void Deconstruct(out bool allowed, out int reason) => throw new InvalidOperationException();
            }

            private sealed class DisposableValidator : IDisposable
            {
                public void Dispose() => throw new InvalidOperationException();
            }

            private sealed class EnumerationValidator
            {
                public EnumerationValidator GetEnumerator() => throw new InvalidOperationException();
                public int Current => 0;
                public bool MoveNext() => false;
            }

            private readonly struct StatusToken
            {
                public static implicit operator bool(StatusToken token) => throw new InvalidOperationException();
            }

            private readonly struct ConvertingDeconstructor
            {
                public void Deconstruct(out StatusToken token, out int count)
                {
                    token = new();
                    count = 0;
                }
            }
            """, modifiers: "internal sealed partial");
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
