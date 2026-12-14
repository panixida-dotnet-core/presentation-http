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
    public Task AuthorizationAfterTaskCollectionSpread(string observation, string caught, bool missing) =>
        AssertAuthorizationAfterBlockingFault(observation, caught, missing);
}
