using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Implicit enumeration faults can bypass authorization")]
    [InlineData("foreach (var item in new StartValidator()) { }", true)]
    [InlineData("foreach (var (item, _) in new StartValidator()) { }", true)]
    [InlineData("foreach (var item in new MoveValidator()) { }", true)]
    [InlineData("foreach (var item in new CurrentValidator()) { }", true)]
    [InlineData("foreach (var item in new ConditionalValidator()) { }", true)]
    [InlineData("foreach (var item in new DisposeValidator()) { }", true)]
    [InlineData("System.Collections.IEnumerable validator = new InterfaceValidator(); foreach (var item in validator) { }", true)]
    [InlineData("try { foreach (var item in new StartValidator()) { } } catch (InvalidOperationException) { }", false)]
    [InlineData("foreach (var item in new EmptyEnumerator()) { }", false)]
    [InlineData("foreach (var item in new EmptyValidator()) { }", false)]
    [InlineData("foreach (var item in new[] { 1, 2 }) { }", false)]
    [InlineData("foreach (var item in ExternalItems()) { }", false)]
    [InlineData("foreach (bool item in new ValidationToken[] { new() }) { }", true)]
    [InlineData("foreach (bool item in new ValidToken[] { new() }) { }", false)]
    [InlineData("foreach (bool item in new ValidationToken[0]) { }", false)]
    [InlineData("foreach (bool item in new ValidationToken[Environment.ProcessorCount]) { }", true)]
    [InlineData("foreach (bool item in Array.Empty<ValidationToken>()) { }", false)]
    [InlineData("foreach (var item in Array.Empty<int>()) { throw new InvalidOperationException(); }", false)]
    [InlineData("foreach (var item in new int[1]) { throw new InvalidOperationException(); }", true)]
    [InlineData("foreach (bool item in Empty<ValidationToken>()) { }", true)]
    [InlineData("foreach (bool? item in new ValidationToken?[] { null }) { }", false)]
    [InlineData("foreach (bool? item in new ValidationToken?[1]) { }", false)]
    [InlineData("foreach (bool? item in new ValidationToken?[] { new ValidationToken(), null }) { }", true)]
    [InlineData("foreach (bool item in new ValidationToken?[] { new ValidationToken() }) { }", true)]
    [InlineData("foreach (bool? item in new NullableToken?[] { null }) { }", true)]
    [InlineData("var tokens = new ValidationToken?[] { null }; tokens[0] = new ValidationToken(); foreach (bool? item in tokens) { }", true)]
    [InlineData("foreach (var (item, count) in new DeconstructingToken[] { new() }) { }", true)]
    [InlineData("foreach ((bool item, int count) in new (ImplicitToken, int)[] { (new(), 1) }) { }", true)]
    [InlineData("foreach (GuardedToken item in new[] { false }) { }", false)]
    [InlineData("foreach (GuardedToken item in new[] { false, false }) { }", false)]
    [InlineData("foreach (GuardedToken item in new[] { false, true }) { }", true)]
    [InlineData("foreach (GuardedToken item in new[] { Environment.TickCount > 0, false }) { }", true)]
    [InlineData("var flags = new[] { true }; foreach (GuardedToken item in flags) { }", true)]
    [InlineData("foreach (RequiredToken item in new bool[1]) { }", true)]
    [InlineData("foreach (GuardedToken item in new bool[1] { }) { }", true, "CS0847")]
    [InlineData("foreach (var item in 1) { }", false, "CS1579")]
    [InlineData("(int Item, int Count)[] values = [.. new StartValidator()];", true)]
    [InlineData("int[] values = [.. new MoveValidator()];", true)]
    [InlineData("var validator = new MoveValidator(); int[] values = [.. validator];", true)]
    [InlineData("int[] values = [.. new CurrentValidator()];", true)]
    [InlineData("int[] values = [.. new EmptyValidator()];", false)]
    [InlineData("int[] values = [.. new DisposeValidator()];", true)]
    [InlineData("try { int[] values = [.. new MoveValidator()]; } catch (InvalidOperationException) { }", false)]
    [InlineData("int[] values = [.. new[] { 1, 2 }];", false)]
    [InlineData("object[] values = [.. (System.Collections.IEnumerable)new InterfaceValidator()];", true)]
    [InlineData("int[] values = [.. new CopyableValues()];", false)]
    [InlineData("int[] values = [.. new DistinctEnumeration()];", false)]
    [InlineData("int[] values = [.. new FaultingEnumerable()];", true)]
    [InlineData("_ = new StoredEnumeration();", true)]
    [InlineData("_ = ReadEnumeration();", true)]
    [InlineData("int[] values = [.. 1];", false, "CS9212")]
    public async Task AuthorizationAfterEnumeration(string enumeration, bool missing, string? compilationError = null)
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
                catch { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                {{enumeration}}
                route.RequireAuthorization();
            }

            private sealed class StartValidator
            {
                public EmptyEnumerator GetEnumerator() => throw new InvalidOperationException();
            }

            private struct EmptyEnumerator
            {
                public (int Item, int Count) Current => default;
                public bool MoveNext() => false;
                public EmptyEnumerator GetEnumerator() => this;
            }

            private struct MoveValidator
            {
                public int Current => 0;
                public MoveValidator GetEnumerator() => this;

                public bool MoveNext()
                {
                    throw new InvalidOperationException();
                }
            }

            private struct CurrentValidator
            {
                public int Current => throw new InvalidOperationException();
                public bool MoveNext() => true;
                public CurrentValidator GetEnumerator() => this;
            }

            private struct ConditionalValidator
            {
                public int Current => throw new InvalidOperationException();
                public bool MoveNext() => Environment.TickCount > 0;
                public ConditionalValidator GetEnumerator() => this;
            }

            private struct EmptyValidator
            {
                public int Current => throw new InvalidOperationException();
                public bool MoveNext() => false;
                public EmptyValidator GetEnumerator() => this;
            }

            private struct DisposeValidator : IDisposable
            {
                public int Current => 0;
                public bool MoveNext() => false;
                public DisposeValidator GetEnumerator() => this;
                void IDisposable.Dispose() => throw new InvalidOperationException();
            }

            private sealed class InterfaceValidator : System.Collections.IEnumerable
            {
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => throw new InvalidOperationException();
            }

            private sealed class CopyableValues : System.Collections.Generic.ICollection<int>
            {
                public int Count => 1;
                public bool IsReadOnly => true;
                public void CopyTo(int[] array, int index) => array[index] = 1;
                public System.Collections.Generic.IEnumerator<int> GetEnumerator() => throw new InvalidOperationException();
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
                public void Add(int value) => throw new NotSupportedException();
                public void Clear() => throw new NotSupportedException();
                public bool Contains(int value) => false;
                public bool Remove(int value) => false;
            }

            private sealed class DistinctEnumeration : System.Collections.Generic.IEnumerable<int>
            {
                public System.Collections.Generic.IEnumerator<int> GetEnumerator() => throw new InvalidOperationException();

                System.Collections.Generic.IEnumerator<int> System.Collections.Generic.IEnumerable<int>.GetEnumerator() =>
                    ((System.Collections.Generic.IEnumerable<int>)new[] { 1 }).GetEnumerator();

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
                    ((System.Collections.Generic.IEnumerable<int>)this).GetEnumerator();
            }

            private sealed class FaultingEnumerable : System.Collections.Generic.IEnumerable<int>
            {
                public System.Collections.Generic.IEnumerator<int> GetEnumerator() => throw new InvalidOperationException();
                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            }

            private readonly struct ValidationToken
            {
                public static explicit operator bool(ValidationToken token) => throw new InvalidOperationException();
            }

            private readonly struct ValidToken
            {
                public static explicit operator bool(ValidToken token) => true;
            }

            private readonly struct ImplicitToken
            {
                public static implicit operator bool(ImplicitToken token) => throw new InvalidOperationException();
            }

            private readonly struct NullableToken
            {
                public static explicit operator bool(NullableToken? token) => throw new InvalidOperationException();
            }

            private readonly struct DeconstructingToken
            {
                public void Deconstruct(out int item, out int count) => throw new InvalidOperationException();
            }

            private readonly struct GuardedToken
            {
                public static explicit operator GuardedToken(bool fail)
                {
                    if (fail) throw new InvalidOperationException();
                    return new();
                }
            }

            private readonly struct RequiredToken
            {
                public static explicit operator RequiredToken(bool valid)
                {
                    if (!valid) throw new InvalidOperationException();
                    return new();
                }
            }

            private static T[] Empty<T>() => new T[1];

            private sealed class StoredEnumeration
            {
                public int[] Values { get; } = [.. new MoveValidator()];
            }

            private static int[] ReadEnumeration() => [.. new MoveValidator()];

            private static extern System.Collections.IEnumerable ExternalItems();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, compilationError is null ? [] : [compilationError]);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
