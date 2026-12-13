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
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, true); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, false); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, Environment.TickCount > 0); } catch { }", true)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterValidation(route, true); } catch (ArgumentException) { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterRecovery(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterHandledValidation(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterAsyncCheck(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeBeforeValidation(route); } catch { }", false)]
    [InlineData("try { " + RegisterRoute + "AuthorizeAfterUnreachableFault(route); } catch { }", false)]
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

            private static void AuthorizeAfterValidation(RouteHandlerBuilder route, bool fail)
            {
                RelayValidation(route, fail);
                route.RequireAuthorization();
            }

            private static void RelayValidation(RouteHandlerBuilder route, bool fail) => Validate(route, fail);

            private static void Validate(RouteHandlerBuilder route, bool fail)
            {
                if (fail) throw new InvalidOperationException();
            }

            private static void AuthorizeAfterRecovery(RouteHandlerBuilder route)
            {
                try { Validate(route, true); }
                catch (InvalidOperationException) { }
                route.RequireAuthorization();
            }

            private static void AuthorizeAfterHandledValidation(RouteHandlerBuilder route)
            {
                ValidateAndRecover(route);
                route.RequireAuthorization();
            }

            private static void ValidateAndRecover(RouteHandlerBuilder route)
            {
                try { Validate(route, true); }
                catch (InvalidOperationException) { }
            }

            private static void AuthorizeAfterAsyncCheck(RouteHandlerBuilder route)
            {
                _ = ValidateAsync(route);
                route.RequireAuthorization();
            }

            private static async Task ValidateAsync(RouteHandlerBuilder route)
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private static void AuthorizeBeforeValidation(RouteHandlerBuilder route)
            {
                route.RequireAuthorization();
                Validate(route, true);
            }

            private static void AuthorizeAfterUnreachableFault(RouteHandlerBuilder route)
            {
                _ = new Action(() => throw new InvalidOperationException());
                if (false) Validate(route, true);
                route.RequireAuthorization();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
