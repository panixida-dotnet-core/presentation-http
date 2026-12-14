using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Instance initializers can fault before a mapping helper applies authorization")]
    [InlineData("private readonly int number = Validate(true);", "public Validator() { }", true)]
    [InlineData("private readonly int number = Validate(false);", "public Validator() { }", false)]
    [InlineData("public int Number { get; } = Validate(true);", "public Validator() { }", true)]
    [InlineData("private event Action Callback = CreateCallback();", "public Validator() { }", true)]
    [InlineData("private static readonly int s_number = Validate(false);", "public Validator() { }", false)]
    [InlineData("private readonly int number = Validate(true);", "public Validator() : this(0) { } private Validator(int number) { }", true)]
    public async Task AuthorizationAfterConstructorInitializer(string member, string constructor, bool missing)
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
                _ = new Validator();
                route.RequireAuthorization();
            }

            private sealed class Validator
            {
                {{member}}
                {{constructor}}
            }

            private static int Validate(bool fail) => fail ? throw new InvalidOperationException() : 0;
            private static Action CreateCallback() => throw new InvalidOperationException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
