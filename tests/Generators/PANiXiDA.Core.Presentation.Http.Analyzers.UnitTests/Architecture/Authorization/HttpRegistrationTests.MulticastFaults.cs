using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A caught fault in an earlier multicast target can bypass authorization")]
    [InlineData("Action<RouteHandlerBuilder> apply = Fail; apply += Authorize; apply(route);", true)]
    [InlineData("Action<RouteHandlerBuilder> apply = Authorize; apply += Fail; apply(route);", false)]
    [InlineData("Action<RouteHandlerBuilder> apply = Pass; apply += Authorize; apply(route);", false)]
    [InlineData("Action<RouteHandlerBuilder> apply = Recover; apply += Authorize; apply(route);", false)]
    [InlineData("Action<RouteHandlerBuilder> apply = FailAsync; apply += Authorize; apply(route);", false)]
    [InlineData("Action apply = FailWithoutArguments; apply += () => route.RequireAuthorization(); apply();", true)]
    [InlineData("Action<RouteHandlerBuilder> apply = new SealedValidator().Fail; apply += Authorize; apply(route);", true)]
    [InlineData("Func<RouteHandlerBuilder, System.Collections.Generic.IEnumerable<int>> apply = Enumerate; _ = apply(route); Authorize(route);", false)]
    [InlineData("Action<RouteHandlerBuilder> apply = Environment.TickCount > 0 ? Fail : Pass; apply += Authorize; apply(route);", true)]
    [InlineData("Action<RouteHandlerBuilder> apply = Environment.TickCount > 0 ? Fail : Authorize; apply(route);", true)]
    public async Task AuthorizationAfterMulticastTarget(string useDelegate, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    {{useDelegate}}
                }
                catch (InvalidOperationException) { }
            }

            private static void Fail(RouteHandlerBuilder route) => throw new InvalidOperationException();

            private static void FailWithoutArguments() => throw new InvalidOperationException();

            private static void Pass(RouteHandlerBuilder route) { }

            private static void Recover(RouteHandlerBuilder route)
            {
                try { Fail(route); }
                catch (InvalidOperationException) { }
            }

            private static async void FailAsync(RouteHandlerBuilder route)
            {
                await Task.CompletedTask;
                throw new InvalidOperationException();
            }

            private static void Authorize(RouteHandlerBuilder route) => route.RequireAuthorization();

            private static System.Collections.Generic.IEnumerable<int> Enumerate(RouteHandlerBuilder route)
            {
                yield return 0;
                throw new InvalidOperationException();
            }

            private abstract class Validator
            {
                public abstract void Fail(RouteHandlerBuilder route);
            }

            private sealed class SealedValidator : Validator
            {
                public override void Fail(RouteHandlerBuilder route) => throw new InvalidOperationException();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
