namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Framework Wait overloads account for timeout, completion, and cancellation")]
    [InlineData("FailAsync().Wait(Timeout.Infinite);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(Timeout.InfiniteTimeSpan);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(TimeSpan.Zero);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(TimeSpan.FromMilliseconds(1));", "AggregateException", true)]
    [InlineData("FailAsync().Wait(FakeFactory.Zero);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(FakeFactory.InfiniteTimeSpan);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(FakeFactory.ShortDelay);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(1);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(CancellationToken.None);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(cancellationToken: default, millisecondsTimeout: Timeout.Infinite);", "AggregateException", true)]
    [InlineData("FailAsync().Wait(-2);", "AggregateException", false)]
    [InlineData("FailAsync().Wait(-2);", "ArgumentOutOfRangeException", true)]
    [InlineData("Task.CompletedTask.Wait(new CancellationToken(true));", "OperationCanceledException", false)]
    [InlineData("Task.FromResult(1).Wait(new CancellationToken(true));", "OperationCanceledException", false)]
    [InlineData("new TaskCompletionSource().Task.Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("new TaskCompletionSource<int>().Task.Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("var source = new TaskCompletionSource(); source.Task.Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("Task pending; if (Environment.TickCount > 0) pending = Task.Delay(1000); else pending = new TaskCompletionSource().Task; pending.Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("new TaskCompletionSource().Task.Wait(0, new CancellationToken(true));", "OperationCanceledException", false)]
    [InlineData("new PendingFixture().Task.Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("new PendingFixture().WaitingTask.Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("Task.Delay(1000).Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("Task.Delay(1000).Wait(FakeFactory.CanceledToken);", "OperationCanceledException", true)]
    [InlineData("Task.FromException(new InvalidOperationException()).Wait(new CancellationToken(true));", "AggregateException", true)]
    [InlineData("Task.FromException(new InvalidOperationException()).Wait(new CancellationToken(true));", "OperationCanceledException", false)]
    [InlineData("Task.FromCanceled(new CancellationToken(true)).Wait(new CancellationToken(true));", "AggregateException", false)]
    [InlineData("Task.FromCanceled(new CancellationToken(true)).Wait(new CancellationToken(true));", "OperationCanceledException", true)]
    [InlineData("Task.WaitAll(millisecondsTimeout: 1, tasks: [FailAsync()]);", "AggregateException", true)]
    [InlineData("Task.WaitAll([FailAsync(), new TaskCompletionSource().Task], 0);", "AggregateException", false)]
    [InlineData("Task.WaitAll([FailAsync()], new CancellationToken(true));", "AggregateException", false)]
    [InlineData("Task.WaitAll([Task.CompletedTask], new CancellationToken(true));", "OperationCanceledException", true)]
    public Task AuthorizationAfterTaskWaitOverload(string observation, string caught, bool missing) =>
        AssertAuthorizationAfterBlockingFault(observation, caught, missing);
}
