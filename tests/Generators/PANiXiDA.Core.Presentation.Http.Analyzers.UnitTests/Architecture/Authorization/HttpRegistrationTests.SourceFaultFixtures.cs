namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string AsyncDisposalFixtures = """
        private static async Task CheckDisposalAsync(bool fail)
        {
            var resource = new AsyncValidator();
            if (fail)
            {
                await using (resource) { }
            }
        }

        private static async Task CheckReturnedDisposalAsync()
        {
            {
                await using var resource = new ReturnedDisposalFault();
            }
        }

        private static async Task CheckDeclaredDisposalAsync()
        {
            await using (IAsyncDisposable resource = new ExplicitAsyncDisposal()) { }
        }

        private static async Task CheckPatternDisposalAsync()
        {
            await using (new ExplicitAsyncDisposal()) { }
        }

        private static async Task CheckInterfaceOnlyDisposalAsync()
        {
            await using (new InterfaceOnlyDisposal()) { }
        }

        private static async Task CheckNullDisposalAsync()
        {
            await using ((ExplicitAsyncDisposal?)null) { }
        }

        private static async Task CheckSynchronousDisposalFaultAsync()
        {
            await using (new SynchronousDisposalFault()) { }
        }

        private static async Task CheckSafeAsyncDisposal()
        {
            await using (new SafeAsyncDisposal()) { }
        }

        private static async Task CheckVirtualDisposalAsync()
        {
            await using (VirtualDisposal resource = new OverriddenDisposalLeaf()) { }
        }

        private static async Task CheckHiddenDisposalAsync()
        {
            await using (VirtualDisposal resource = new HiddenDisposal()) { }
        }

        private sealed class AsyncValidator
        {
            public async ValueTask DisposeAsync()
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }
        }

        private sealed class ReturnedDisposalFault
        {
            public ValueTask DisposeAsync() => ValueTask.FromException(new InvalidOperationException());
        }

        private sealed class ExplicitAsyncDisposal : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;

            ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.FromException(new InvalidOperationException());
        }

        private sealed class InterfaceOnlyDisposal : IAsyncDisposable
        {
            ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.FromException(new InvalidOperationException());
        }

        private sealed class SynchronousDisposalFault
        {
            public ValueTask DisposeAsync() => throw new InvalidOperationException();
        }

        private sealed class SafeAsyncDisposal
        {
            public async ValueTask DisposeAsync() => await Task.CompletedTask;
        }

        private class VirtualDisposal
        {
            public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        private class OverriddenDisposal : VirtualDisposal
        {
            public override ValueTask DisposeAsync() => ValueTask.FromException(new InvalidOperationException());
        }

        private sealed class OverriddenDisposalLeaf : OverriddenDisposal;

        private sealed class HiddenDisposal : VirtualDisposal
        {
            public new ValueTask DisposeAsync() => ValueTask.FromException(new InvalidOperationException());
        }
        """;

    private const string ObservedTaskFieldFixtures = """
        private static class StoredTasks
        {
            internal static readonly Task Failure = Task.FromException(new InvalidOperationException());
            internal static readonly Task Alias = Failure;
            internal static readonly Task Reassigned = Task.FromException(new InvalidOperationException());
            internal static Task Mutable = Task.FromException(new InvalidOperationException());
            internal static readonly Task Uninitialized;

            static StoredTasks()
            {
                _ = Failure;
                StoredTasks.Reassigned = Task.CompletedTask;
            }
        }

        private sealed class StoredTaskInstance
        {
            internal readonly Task Failure = Task.FromException(new InvalidOperationException());
        }

        private sealed class StoredTaskInput(bool fail)
        {
            internal readonly Task Failure = fail ? Task.FromException(new InvalidOperationException()) : Task.CompletedTask;
        }

        private sealed class StoredTaskReset
        {
            internal readonly Task Failure = Task.FromException(new InvalidOperationException());

            public StoredTaskReset() => this.Failure = Task.CompletedTask;
        }

        private sealed class StoredTaskInit
        {
            internal readonly Task Failure = Task.FromException(new InvalidOperationException());

            internal Task Replacement { init => this.Failure = value; }
        }

        private sealed class StoredTaskInitRead
        {
            internal readonly Task Failure = Task.FromException(new InvalidOperationException());

            internal bool Control { init { _ = Failure; } }
        }

        private static class RecursiveTasksFields
        {
            internal static readonly Task First = Second;
            internal static readonly Task Second = First;
        }
        """;

    private const string CollectionBuilderFixtures = """
        [System.Runtime.CompilerServices.CollectionBuilder(typeof(FixtureCollections), nameof(FixtureCollections.BuildFaulting))]
        private sealed class FaultingCollection : System.Collections.Generic.List<int>;

        [System.Runtime.CompilerServices.CollectionBuilder(typeof(FixtureCollections), nameof(FixtureCollections.BuildCompleted))]
        private sealed class CompletedCollection : System.Collections.Generic.List<int>;

        private static class FixtureCollections
        {
            public static FaultingCollection BuildFaulting(ReadOnlySpan<int> items) => throw new InvalidOperationException();

            public static CompletedCollection BuildCompleted(ReadOnlySpan<int> items) => new();
        }
        """;

    private const string ObservedTaskCollectionFieldFixtures = """
        private static readonly Task[] FailedTasks = [Task.FromException(new InvalidOperationException())];
        private static readonly Task[] CompletedTaskArray = new[] { Task.CompletedTask };
        private static readonly Task[] RecursiveArray = [Task.WhenAll(RecursiveArray!)];
        private static readonly Task[] StoredArrayAlias = AccessibleTasks;
        private static readonly Task[] MutatedTasks = [Task.FromException(new InvalidOperationException())];
        private static readonly Task[] EscapedTasks = [Task.FromException(new InvalidOperationException())];
        internal static readonly Task[] AccessibleTasks = [Task.FromException(new InvalidOperationException())];

        private static Task JoinFailedTasks() => Task.WhenAll(FailedTasks);

        private static void ResetTasks() => ListEndpoint.MutatedTasks[0] = Task.CompletedTask;

        private static Task[] ExposeTasks() => EscapedTasks;

        private static class NestedTaskArrays
        {
            private static readonly Task[] Values = [Task.FromException(new InvalidOperationException())];

            public static Task Join() => Task.WhenAll(NestedTaskArrays.Values);
        }

        private sealed class TaskArrayOwner
        {
            private readonly Task[] values = [Task.FromException(new InvalidOperationException())];

            public Task Join() => Task.WhenAll(values);

            public static Task[]? Expose(TaskArrayOwner? owner) => owner?.values;
        }
        """;
}
