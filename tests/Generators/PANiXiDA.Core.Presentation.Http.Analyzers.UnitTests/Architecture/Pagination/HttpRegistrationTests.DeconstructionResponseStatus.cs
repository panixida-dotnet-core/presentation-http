using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Deconstruction matches the response status target and its assigned value")]
    [InlineData("context.Response.StatusCode = 404; (context.Response.StatusCode, _) = (400, 0);", false)]
    [InlineData("(context.Response.StatusCode, _) = (400, 0);", false)]
    [InlineData("context.Response.StatusCode = 404; (context.Response.StatusCode, _) = (200, 0);", true)]
    [InlineData("var values = (400, 0); (context.Response.StatusCode, _) = values;", false)]
    [InlineData("(_, (context.Response.StatusCode, _)) = (0, (skip ? 400 : 404, 0));", false)]
    [InlineData("(context.Response.StatusCode, context.Response.StatusCode) = (200, 400);", false)]
    [InlineData("(context.Response.StatusCode, context.Response.StatusCode) = (400, 200);", true)]
    [InlineData("context.Response.StatusCode = 404; (new DefaultHttpContext().Response.StatusCode, _) = (200, 0);", false)]
    [InlineData("(new Probe().StatusCode, context.Response.StatusCode) = (200, 404);", false)]
    [InlineData("context.Response.StatusCode = 404; int[] values = new int[600]; (values[context.Response.StatusCode], _) = (200, 0);", false)]
    [InlineData("context.Response.StatusCode = 404; (context.Response.StatusCode, _) = LoadStatus();", true)]
    [InlineData("context.Response.StatusCode = 404; (LoadContext().Response.StatusCode, _) = (200, 0);", true)]
    [InlineData("(LoadContext().Response.StatusCode, _) = (400, 0);", true)]
    public async Task PaginationStatusFromDeconstruction(string statements, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet("/page", Handle).Produces<PaginationResult<string>>();

            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, HttpContext context, bool usePage, bool skip)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{statements}}
                return Results.Empty;
            }

            private static extern (int Status, int Other) LoadStatus();
            private static extern HttpContext LoadContext();

            private sealed class Probe
            {
                public int StatusCode { get; set; }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
