using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string RegisterRoute = "var route = builder.MapGet(builder.Route, TypedResults.NoContent);";
    private const string WaitForFault = "After(route, Task.FromException(new InvalidOperationException())).Wait();";

    [Theory(DisplayName = "Caught task faults cannot establish authorization on a registered route")]
    [InlineData("try { " + RegisterRoute + WaitForFault + " } catch { }", true)]
    [InlineData("try { " + RegisterRoute + WaitForFault + " } catch { return; }", true)]
    [InlineData("try { " + RegisterRoute + WaitForFault + " } catch { throw; }", false)]
    [InlineData("try { " + RegisterRoute + " _ = AuthorizeResult(route).Result; } catch { }", true)]
    [InlineData("try { " + RegisterRoute + " _ = AuthorizeResult(route).Result; } catch { throw; }", false)]
    [InlineData("try { " + RegisterRoute + WaitForFault + " } catch when (false) { }", false)]
    [InlineData("try { " + RegisterRoute + WaitForFault + " } catch when (Environment.TickCount > 0) { }", true)]
    [InlineData("try { " + RegisterRoute + " WaitInHelper(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + " WaitInHelper(route); } catch { throw; }", false)]
    [InlineData("try { try { " + RegisterRoute + WaitForFault + " } catch { throw; } } catch { }", true)]
    [InlineData(RegisterRoute + " IgnoreFaultAsync(route).Wait();", true)]
    [InlineData("try { " + RegisterRoute + " After(route, Task.CompletedTask).Wait(); } catch { }", false)]
    [InlineData(RegisterRoute + "AuthorizeUnlessFaulted(route, Environment.TickCount > 0).Wait();", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeUnlessFaulted(route, Environment.TickCount > 0).Wait(); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeUnlessFaulted(route, Environment.TickCount > 0).Wait(); } catch { throw; }", false)]
    [InlineData(RegisterRoute + "_ = AuthorizeUnlessFaulted(route, Environment.TickCount > 0);", true)]
    public async Task AuthorizationRequiresSuccessfulCompletion(string body, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{body}}
            }

            private static async Task After(RouteHandlerBuilder route, Task ready)
            {
                await ready;
                route.RequireAuthorization();
            }

            private static void WaitInHelper(RouteHandlerBuilder route) => {{WaitForFault.TrimEnd(';')}};

            private static async Task<int> AuthorizeResult(RouteHandlerBuilder route)
            {
                await After(route, Task.FromException(new InvalidOperationException()));
                return 1;
            }

            private static async Task IgnoreFaultAsync(RouteHandlerBuilder route)
            {
                try { await After(route, Task.FromException(new InvalidOperationException())); }
                catch { }
            }

            private static async Task AuthorizeUnlessFaulted(RouteHandlerBuilder route, bool fail)
            {
                if (fail) throw new InvalidOperationException();
                await Task.CompletedTask;
                route.RequireAuthorization();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
