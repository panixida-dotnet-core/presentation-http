using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Source constructor effects apply before object initializers")]
    [InlineData("context.Response.StatusCode = 404; _ = new StatusWriter(context.Response, 200);", true)]
    [InlineData("context.Response.StatusCode = 404; _ = new StatusWriter(new DefaultHttpContext().Response, 200);", false)]
    [InlineData("_ = new StatusWriter(code: 404, response: context.Response);", false)]
    [InlineData("_ = new StatusWriter(context.Response, 404) { Marker = context.Response.StatusCode = 200 };", true)]
    [InlineData("StatusWriter value = new(context.Response, 200) { Marker = context.Response.StatusCode = 404 };", false)]
    [InlineData("_ = new StatusWriter(context.Response, 404); context.Response.StatusCode = 200;", true)]
    [InlineData("if (skip) _ = new StatusWriter(context.Response, 404);", true)]
    [InlineData("_ = new InitializedWriter(context.Response, 404);", false)]
    [InlineData("context.Response.StatusCode = 404; _ = new InitializedWriter(context.Response, 200);", true)]
    [InlineData("context.Response.StatusCode = 404; _ = new DeferredWriter(context.Response);", false)]
    public async Task PaginationStatusFromConstructors(string statements, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet("/page", Handle).Produces<PaginationResult<string>>();

            private static IResult Handle([AsParameters] PaginationParameters parameters, HttpContext context, bool usePage, bool skip)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{statements}}
                return Results.Empty;
            }

            private sealed class StatusWriter
            {
                public StatusWriter(HttpResponse response, int code) => response.StatusCode = code;

                public int Marker { get; set; }
            }

            private sealed class InitializedWriter(HttpResponse response, int code)
            {
                public int Code { get; } = response.StatusCode = code;
            }

            private sealed class DeferredWriter(HttpResponse response)
            {
                public void Uncalled() => response.StatusCode = 200;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
