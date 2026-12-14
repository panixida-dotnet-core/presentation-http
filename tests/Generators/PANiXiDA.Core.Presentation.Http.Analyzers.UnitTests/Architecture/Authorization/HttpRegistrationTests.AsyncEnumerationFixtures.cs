namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string AsyncEnumerationFixtures = """
        private static async Task EnumerateWithAcquisitionFault()
        {
            await foreach (var item in new FaultingAsyncEnumerable()) { }
        }

        private static async Task EnumerateWithAdvanceFault()
        {
            await foreach (var item in new FaultingAdvance()) { }
        }

        private static async Task EnumerateWithCleanupFault()
        {
            await foreach (var item in new FaultingCleanup()) { }
        }

        private static async Task EnumerateWithCurrentFault()
        {
            await foreach (var item in new FaultingCurrent()) { }
        }

        private static async Task EnumerateNoValues()
        {
            await foreach (var item in new EmptyAsyncEnumerator()) { }
        }

        private sealed class FaultingAsyncEnumerable
        {
            public EmptyAsyncEnumerator GetAsyncEnumerator() => throw new InvalidOperationException();
        }

        private sealed class EmptyAsyncEnumerator
        {
            public EmptyAsyncEnumerator GetAsyncEnumerator() => this;
            public async ValueTask<bool> MoveNextAsync()
            {
                await Task.CompletedTask;
                return false;
            }

            public int Current => throw new InvalidOperationException();
        }

        private sealed class FaultingAdvance
        {
            public FaultingAdvance GetAsyncEnumerator() => this;
            public ValueTask<bool> MoveNextAsync() => ValueTask.FromException<bool>(new InvalidOperationException());
            public int Current => 0;
        }

        private sealed class FaultingCleanup
        {
            public FaultingCleanup GetAsyncEnumerator() => this;
            public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(false);
            public ValueTask DisposeAsync() => ValueTask.FromException(new InvalidOperationException());
            public int Current => 0;
        }

        private sealed class FaultingCurrent
        {
            public FaultingCurrent GetAsyncEnumerator() => this;
            public ValueTask<bool> MoveNextAsync() => ValueTask.FromResult(true);
            public int Current => throw new InvalidOperationException();
        }
        """;
}
