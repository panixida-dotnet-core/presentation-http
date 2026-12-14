using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An unsafe helper block can declare authorization on entry")]
    [InlineData("route.RequireAuthorization();", false)]
    [InlineData("if (skip) return; route.RequireAuthorization();", true)]
    [InlineData("Validate(); route.RequireAuthorization();", true)]
    public async Task AuthorizationInsideUnsafeBlock(string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route, skip: true);
                }
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route, bool skip)
            {
                unsafe
                {
                    {{policy}}
                }
            }

            private static void Validate() => throw new InvalidOperationException();
            """);
        var project = workspace.Project;
        var options = (CSharpCompilationOptions)project.CompilationOptions!;

        var diagnostics = await HttpWorkspace.AnalyzeAsync(project.WithCompilationOptions(options.WithAllowUnsafe(true)));

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
