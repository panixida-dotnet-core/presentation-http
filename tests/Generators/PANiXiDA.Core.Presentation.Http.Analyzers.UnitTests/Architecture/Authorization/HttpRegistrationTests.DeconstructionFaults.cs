using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Deconstruction faults can bypass a mapping helper's authorization declaration")]
    [InlineData("var (valid, code) = new Validator();", "true", true)]
    [InlineData("var (valid, (allowed, code)) = (true, new Validator());", "true", true)]
    [InlineData("var (valid, code) = new SafeValidator();", "true", false)]
    [InlineData("var (valid, code) = (true, 0);", "true", false)]
    [InlineData("var (valid, code) = fail;", "false", false)]
    [InlineData("var (valid, code) = fail;", "true", true)]
    [InlineData("var (valid, (allowed, code)) = (true, fail);", "true", true)]
    [InlineData("var (valid, code) = 2;", "true", false)]
    public async Task AuthorizationAfterDeconstructMethod(string deconstruction, string fail, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route, {{fail}});
                }
                catch { }
            }

            private static void Authorize(RouteHandlerBuilder route, bool fail)
            {
                {{deconstruction}}
                route.RequireAuthorization();
            }

            private sealed class Validator
            {
                public void Deconstruct(out bool valid, out int code) => throw new InvalidOperationException();
            }

            private sealed class SafeValidator
            {
                public void Deconstruct(out bool valid, out int code)
                {
                    valid = true;
                    code = 0;
                }
            }
            """);
        workspace.Add("BooleanDeconstruction.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal static class BooleanDeconstruction
            {
                internal static void Deconstruct(this bool fail, out bool valid, out int code)
                {
                    if (fail) throw new InvalidOperationException();
                    valid = true;
                    code = 0;
                }

                internal static void Deconstruct(this int depth, out bool valid, out int code)
                {
                    if (depth > 0)
                    {
                        (valid, code) = depth - 1;
                        return;
                    }

                    valid = true;
                    code = 0;
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
