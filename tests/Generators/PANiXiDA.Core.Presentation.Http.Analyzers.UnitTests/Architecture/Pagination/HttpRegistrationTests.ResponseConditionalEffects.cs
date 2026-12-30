using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Conditional expressions preserve the status guaranteed across reachable branches")]
    [InlineData("_ = flag ? (context.Response.StatusCode = 404) : (context.Response.StatusCode = 400);", false)]
    [InlineData("_ = flag ? (context.Response.StatusCode = 404) : (context.Response.StatusCode = 200);", true)]
    [InlineData("_ = flag ? (context.Response.StatusCode = 200) : (context.Response.StatusCode = 404);", true)]
    [InlineData("_ = true ? (context.Response.StatusCode = 404) : (context.Response.StatusCode = 200);", false)]
    [InlineData("_ = false ? (context.Response.StatusCode = 200) : (context.Response.StatusCode = 404);", false)]
    [InlineData("_ = (context.Response.StatusCode = 404) == 404 ? 1 : 2;", false)]
    [InlineData("_ = flag && (skip ? (context.Response.StatusCode = 404) : (context.Response.StatusCode = 400)) == 404;", true)]
    [InlineData("context.Response.StatusCode = 404; _ = flag && (skip ? (context.Response.StatusCode = 200) : (context.Response.StatusCode = 400)) == 400;", true)]
    [InlineData("context.Response.StatusCode = 404; _ = flag && (skip ? (context.Response.StatusCode = 404) : (context.Response.StatusCode = 400)) == 400;", false)]
    [InlineData("_ = flag ? (skip ? (context.Response.StatusCode = 404) : (context.Response.StatusCode = 401)) : (context.Response.StatusCode = 400);", false)]
    public async Task PaginationStatusFromConditionalEffects(string statements, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage, bool flag, bool skip)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{statements}}
                return Results.Empty;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
