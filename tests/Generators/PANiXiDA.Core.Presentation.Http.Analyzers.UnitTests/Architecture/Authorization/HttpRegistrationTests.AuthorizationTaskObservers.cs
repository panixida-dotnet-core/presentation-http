using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string CompleteTask = "private static void Complete(Task task) => task.GetAwaiter().GetResult();";
    private const string ConditionalCompletion = "private static void Complete(bool skip, Task task) { if (skip) return; task.GetAwaiter().GetResult(); }";
    private const string CompleteTasks = "private static void Complete(Task[] tasks) => Task.WaitAll(tasks);";

    [Theory(DisplayName = "Authorization completion follows guaranteed blocking source helpers")]
    [InlineData("Complete(AuthorizeAsync(route));", CompleteTask, false)]
    [InlineData("Complete(new[] { AuthorizeAsync(route) });", CompleteTasks, false)]
    [InlineData("var pending = AuthorizeAsync(route); Complete(tasks: [pending]);", CompleteTasks, false)]
    [InlineData("Task[] tasks = [AuthorizeAsync(route)]; Complete(tasks);", CompleteTasks, false)]
    [InlineData("Complete(new[] { AuthorizeAsync(route) });",
        "private static void Complete(Task[] tasks) { tasks[0] = Task.CompletedTask; Task.WaitAll(tasks); }", true)]
    [InlineData("Complete(new[] { AuthorizeAsync(route) });",
        "private static void Complete(Task[] tasks) { tasks = [Task.CompletedTask]; Task.WaitAll(tasks); }", true)]
    [InlineData("_ = AuthorizeAsync(route); Complete(OtherTasks());",
        CompleteTasks + " private static Task[] OtherTasks() => [Task.CompletedTask];", true)]
    [InlineData("var pending = AuthorizeAsync(route); Complete(skip ? [pending] : [Task.CompletedTask]);", CompleteTasks, true)]
    [InlineData("var pending = AuthorizeAsync(route); Complete(task: pending, skip: false);", ConditionalCompletion, false)]
    [InlineData("var pending = AuthorizeAsync(route); Complete(task: pending, skip: true);", ConditionalCompletion, true)]
    [InlineData("Complete(AuthorizeAsync(route));",
        "private static void Complete(Task task) => Wait(task); private static void Wait(Task task) => task.GetAwaiter().GetResult();", false)]
    [InlineData("var pending = AuthorizeAsync(route); Complete(); void Complete() => pending.GetAwaiter().GetResult();", "", false)]
    [InlineData("_ = AuthorizeAsync(route); Complete(Task.CompletedTask);", CompleteTask, true)]
    [InlineData("Action<Task> observer = Environment.TickCount > 0 ? Complete : _ => { }; observer(AuthorizeAsync(route));", CompleteTask, true)]
    [InlineData("Complete(AuthorizeAsync(route));", "private static async void Complete(Task task) => await task;", true)]
    [InlineData("Complete(AuthorizeAsync(route));",
        "private static void Complete(Task task) { try { Validate(); task.GetAwaiter().GetResult(); } catch (InvalidOperationException) { } }", true)]
    [InlineData("try { Complete(AuthorizeAsync(route)); } catch (InvalidOperationException) { }",
        "private static void Complete(Task task) { Validate(); task.GetAwaiter().GetResult(); }", true)]
    public async Task AuthorizationTaskObservedInSourceHelper(string observation, string helpers, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                var skip = Environment.TickCount > 0;
                {{observation}}
            }

            private static async Task AuthorizeAsync(RouteHandlerBuilder route)
            {
                await Task.Delay(1);
                route.RequireAuthorization();
            }

            private static void Validate() => throw new InvalidOperationException();

            {{helpers}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
