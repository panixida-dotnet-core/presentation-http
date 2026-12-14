using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string ThrowingTypeInitializer = "static Validator() => throw new InvalidOperationException();";

    [Theory(DisplayName = "A source type initializer can fault before an instance constructor applies authorization")]
    [InlineData(ThrowingTypeInitializer, "", true)]
    [InlineData(ThrowingTypeInitializer, "(TypeInitializationException)", true)]
    [InlineData(ThrowingTypeInitializer, "(InvalidOperationException)", false)]
    [InlineData(ThrowingTypeInitializer, "(TypeInitializationException)", true, "")]
    [InlineData("static Validator() { try { throw new InvalidOperationException(); } catch (InvalidOperationException) { } }", "", false)]
    [InlineData("private static readonly int s_value = Fail(); static Validator() { }", "(TypeInitializationException)", true)]
    public async Task AuthorizationAfterTypeInitializer(string members, string recovery, bool missing, string instanceConstructor = "public Validator() { }")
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
                catch {{recovery}} { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                _ = new Validator();
                route.RequireAuthorization();
            }

            private static int Fail() => throw new InvalidOperationException();

            private sealed class Validator
            {
                {{instanceConstructor}}
                {{members}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
