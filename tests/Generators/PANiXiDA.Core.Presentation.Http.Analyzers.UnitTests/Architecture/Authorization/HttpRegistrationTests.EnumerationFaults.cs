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

            private static extern System.Collections.IEnumerable ExternalItems();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, compilationError is null ? [] : [compilationError]);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
