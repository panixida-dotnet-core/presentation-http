namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Aggregate task observations follow known collection spreads")]
    [InlineData("Task.WhenAll((Task[])[.. new[] { Task.FromException(new InvalidOperationException()) }]).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("Task.WhenAll((Task[])[.. (Task[])[Task.CompletedTask, .. new[] { FailAsync() }]]).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("var tasks = new[] { FailAsync() }; Task.WaitAll((Task[])[.. tasks]);", "AggregateException", true)]
    [InlineData("var tasks = new[] { FailAsync() }; tasks[0] = Task.CompletedTask; Task.WaitAll((Task[])[.. tasks]);", "AggregateException", false)]
    [InlineData("Task.WaitAll((Task[])[.. (Task[])[]]);", "AggregateException", false)]
    [InlineData("Task.WaitAll((Task[])[.. new Task[0], FailAsync()]);", "AggregateException", true)]
    [InlineData("JoinBoundTasks([Task.FromException(new InvalidOperationException())]).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("JoinBoundTasks([Task.CompletedTask]).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("ForwardBoundTasks([Choose(true)]).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("ForwardBoundTasks([Choose(false)]).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("JoinBoundSpread([FailAsync()]).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("var tasks = new[] { FailAsync() }; JoinBoundTasks(tasks).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("var tasks = new[] { FailAsync() }; _ = FakeFactory.ReadSharedTasks(); JoinBoundTasks(tasks).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("var tasks = new[] { FailAsync() }; tasks[0] = Task.CompletedTask; JoinBoundTasks(tasks).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("JoinChangedTasks([FailAsync()]).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("JoinReassignedTasks([FailAsync()]).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("PollBoundTasks([FailAsync()]);", "AggregateException", true)]
    [InlineData("PollBoundTasks([FailAsync(), new TaskCompletionSource().Task]);", "AggregateException", false)]
    [InlineData("JoinConditionalTasks(true).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("JoinConditionalTasks(false).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("JoinConditionalTasks(Environment.TickCount > 0).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("JoinSwitchTasks(1).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("JoinSwitchTasks(2).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("JoinCoalescedTasks(null).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("JoinCoalescedTasks([Task.CompletedTask]).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("JoinCoalescedTasks(new[] { Task.CompletedTask }).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("JoinConditionalSpread(true).GetAwaiter().GetResult();", "InvalidOperationException", true)]
    [InlineData("JoinConditionalSpread(false).GetAwaiter().GetResult();", "InvalidOperationException", false)]
    [InlineData("PollConditionalTasks(true);", "AggregateException", false)]
    [InlineData("PollConditionalTasks(false);", "AggregateException", true)]
    [InlineData("PollConditionalTasks(Environment.TickCount > 0);", "AggregateException", true)]
    public Task AuthorizationAfterTaskCollectionSpread(string observation, string caught, bool missing) =>
        AssertAuthorizationAfterBlockingFault(observation, caught, missing);
}
