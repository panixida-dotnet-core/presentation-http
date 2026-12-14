using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string AwaitingPolicyMapping = """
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
            ValidateAsync().GetAwaiter().GetResult();
            route.RequireAuthorization();
        }
        """;

    [Theory(DisplayName = "Faults from bound await members can skip authorization")]
    [InlineData("await new Validator();", "throw new InvalidOperationException()", "true", "", true)]
    [InlineData("await new Validator();", "new()", "throw new InvalidOperationException()", "", true)]
    [InlineData("await new Validator();", "new()", "true", "throw new InvalidOperationException();", true)]
    [InlineData("try { await new Validator(); } catch (InvalidOperationException) { }", "throw new InvalidOperationException()", "true", "", false)]
    [InlineData("await new Validator();", "new()", "true", "", false)]
    [InlineData("await 1;", "new()", "true", "", false, "CS1061")]
    public async Task AuthorizationAfterAwaitPattern(string awaitStatement, string getAwaiter, string completed, string getResult, bool missing,
        string? compilationError = null)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            {{AwaitingPolicyMapping}}

            private static async Task ValidateAsync()
            {
                {{awaitStatement}}
            }

            private sealed class Validator
            {
                public ValidationAwaiter GetAwaiter() => {{getAwaiter}};
            }

            private sealed class ValidationAwaiter : System.Runtime.CompilerServices.INotifyCompletion
            {
                public bool IsCompleted => {{completed}};
                public void OnCompleted(Action continuation) => continuation();
                public void GetResult() { {{getResult}} }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, compilationError is null ? [] : [compilationError]);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Extension awaiters bind the awaited receiver as their first argument")]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task AuthorizationAfterExtensionAwaiter(string receiver, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.Add("Features/Widgets/Read/List/ValidationExtensions.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal static class ValidationExtensions
            {
                public static System.Runtime.CompilerServices.TaskAwaiter GetAwaiter(this bool shouldFail)
                {
                    if (shouldFail) throw new InvalidOperationException();
                    return Task.CompletedTask.GetAwaiter();
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            {{AwaitingPolicyMapping}}

            private static async Task ValidateAsync() => await {{receiver}};
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
