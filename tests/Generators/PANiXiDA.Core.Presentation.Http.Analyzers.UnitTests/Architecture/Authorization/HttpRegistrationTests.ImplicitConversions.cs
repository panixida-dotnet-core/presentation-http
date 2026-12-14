using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Implicit calls can fault before authorization")]
    [InlineData("""Log($"checking");""", true)]
    [InlineData("""LogSafe($"checking");""", false)]
    [InlineData("""LogWhen(true, 1, $"checking");""", true)]
    [InlineData("""LogWhen(marker: 1, fail: false, text: $"checking");""", false)]
    [InlineData("""try { Log($"checking"); } catch (InvalidOperationException) { }""", false)]
    [InlineData("lock (new ThrowingGate()) { route.RequireAuthorization(); }", true)]
    [InlineData("bool[] values = [.. new[] { new ValidationToken() }];", true)]
    [InlineData("bool[] values = [.. Array.Empty<ValidationToken>()];", false)]
    [InlineData("bool?[] values = [.. new ValidationToken?[1]];", false)]
    [InlineData("bool?[] values = [.. new ValidationToken?[] { null }];", false)]
    [InlineData("bool?[] values = [.. new ValidationToken?[] { null, new ValidationToken() }];", true)]
    [InlineData("bool[] values = [.. new EmptyTokens()];", false)]
    [InlineData("bool[] values = [.. new AvailableTokens()];", true)]
    [InlineData("GuardedToken[] values = [.. new[] { false }];", false)]
    [InlineData("GuardedToken[] values = [.. new[] { true }];", true)]
    public async Task AuthorizationAfterImplicitCalls(string beforePolicy, bool missing)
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
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                {{beforePolicy}}
                route.RequireAuthorization();
            }

            private static void Log(FaultingLogRequest text) { }
            private static void LogSafe(AvailableLogRequest text) { }

            private static void LogWhen(bool fail, int marker,
                [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument(nameof(fail))] ConditionalLogRequest text) { }

            private sealed class ThrowingGate
            {
                public ThrowingGate() => throw new InvalidOperationException();
            }

            [System.Runtime.CompilerServices.InterpolatedStringHandler]
            private struct FaultingLogRequest
            {
                public FaultingLogRequest(int literalLength, int formattedCount) => throw new InvalidOperationException();
                public void AppendLiteral(string text) { }
            }

            [System.Runtime.CompilerServices.InterpolatedStringHandler]
            private struct AvailableLogRequest
            {
                public AvailableLogRequest(int literalLength, int formattedCount) { }
                public void AppendLiteral(string text) { }
            }

            [System.Runtime.CompilerServices.InterpolatedStringHandler]
            private struct ConditionalLogRequest
            {
                public ConditionalLogRequest(int literalLength, int formattedCount, bool fail)
                {
                    if (fail) throw new InvalidOperationException();
                }

                public void AppendLiteral(string text) { }
            }

            private readonly struct ValidationToken
            {
                public static implicit operator bool(ValidationToken token) => throw new InvalidOperationException();
            }

            private readonly struct GuardedToken
            {
                public static implicit operator GuardedToken(bool fail)
                {
                    if (fail) throw new InvalidOperationException();
                    return new();
                }
            }

            private struct EmptyTokens
            {
                public ValidationToken Current => new();
                public EmptyTokens GetEnumerator() => this;
                public bool MoveNext() => false;
            }

            private struct AvailableTokens
            {
                private bool moved;

                public ValidationToken Current => new();
                public AvailableTokens GetEnumerator() => this;

                public bool MoveNext()
                {
                    if (moved) return false;
                    moved = true;
                    return true;
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
