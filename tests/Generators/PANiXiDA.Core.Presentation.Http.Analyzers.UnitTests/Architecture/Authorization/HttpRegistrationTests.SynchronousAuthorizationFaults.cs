using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string AuthorizeRoute = "Authorize(route, Environment.TickCount > 0);";

    [Theory(DisplayName = "A caught synchronous fault may leave a registered route without authorization")]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch { return; }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch { throw; }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch when (false) { }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch when (Environment.TickCount > 0) { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (InvalidOperationException) { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (SystemException) { }", true)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (InvalidOperationException) { throw; } catch (Exception) { }", false)]
    [InlineData("try { " + RegisterRoute + AuthorizeRoute + " } catch (InvalidOperationException) when (false) { } catch (Exception) { }", true)]
    [InlineData("try { " + RegisterRoute + "Authorize(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "Forward(route); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "Recover(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeVariable(route, new InvalidOperationException()); } catch { }", true)]
    [InlineData(RegisterRoute + AuthorizeRoute, false)]
    [InlineData("try { " + RegisterRoute + "if (Environment.TickCount > 0) throw new InvalidOperationException(); route.RequireAuthorization(); } catch { }", true)]
    [InlineData("try { if (Environment.TickCount > 0) throw new InvalidOperationException(); " + RegisterRoute + "route.RequireAuthorization(); } catch { }", false)]
    public async Task SynchronousAuthorizationFaults(string mapping, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{mapping}}
            }

            private static void Authorize(RouteHandlerBuilder route, bool fail)
            {
                if (fail) throw new InvalidOperationException();
                route.RequireAuthorization();
            }

            private static void Forward(RouteHandlerBuilder route) => {{AuthorizeRoute.TrimEnd(';')}};

            private static void Recover(RouteHandlerBuilder route)
            {
                try { if (Environment.TickCount > 0) throw new InvalidOperationException(); }
                catch (InvalidOperationException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeVariable(RouteHandlerBuilder route, Exception error)
            {
                try { if (Environment.TickCount > 0) throw error; }
                catch (ArgumentException) { }
                route.RequireAuthorization();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
