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
    [InlineData("foreach (var item in new DisposeValidator()) { }", true)]
    [InlineData("System.Collections.IEnumerable validator = new InterfaceValidator(); foreach (var item in validator) { }", true)]
    [InlineData("try { foreach (var item in new StartValidator()) { } } catch (InvalidOperationException) { }", false)]
    [InlineData("foreach (var item in new EmptyEnumerator()) { }", false)]
    [InlineData("foreach (var item in new EmptyValidator()) { }", false)]
    [InlineData("foreach (var item in new[] { 1, 2 }) { }", false)]
    [InlineData("foreach (var item in ExternalItems()) { }", false)]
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

            private static extern System.Collections.IEnumerable ExternalItems();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, compilationError is null ? [] : [compilationError]);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
