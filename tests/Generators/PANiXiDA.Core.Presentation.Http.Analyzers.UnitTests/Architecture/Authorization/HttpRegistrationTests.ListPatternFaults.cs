using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A list pattern can invoke the length getter before the mapping helper authorizes a route")]
    [InlineData("new Validator()", "[]", "throw new InvalidOperationException()", true)]
    [InlineData("new Validator()", "[0]", "throw new InvalidOperationException()", true)]
    [InlineData("new Validator()", "[_]", "throw new InvalidOperationException()", true)]
    [InlineData("(new Validator(), true)", "([], true)", "throw new InvalidOperationException()", true)]
    [InlineData("new Validator()", "[]", "0", false)]
    [InlineData("new Validator()", "[..]", "throw new InvalidOperationException()", false)]
    [InlineData("new Validator()", "[.. _]", "throw new InvalidOperationException()", false)]
    [InlineData("new Validator()", "[.. var _]", "throw new InvalidOperationException()", false)]
    [InlineData("((Validator?)null)", "[]", "throw new InvalidOperationException()", false)]
    [InlineData("Array.Empty<int>()", "[]", "throw new InvalidOperationException()", false)]
    public async Task AuthorizationAfterListPatternLength(string operand, string pattern, string length, bool missing)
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
                _ = {{operand}} is {{pattern}};
                route.RequireAuthorization();
            }

            private sealed class Validator
            {
                public int Length => {{length}};
                public int this[int index] => 0;
                public Validator Slice(int start, int length) => this;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
