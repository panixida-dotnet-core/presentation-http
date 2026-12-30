using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Source setters bind the response, indexer arguments, and assigned status")]
    [InlineData("context.Response.StatusCode = 404; StatusWriter.Reset = context.Response;", true)]
    [InlineData("StatusWriter.Reject = context.Response;", false)]
    [InlineData("context.Response.StatusCode = 404; StatusWriter.Reset = new DefaultHttpContext().Response;", false)]
    [InlineData("StatusWriter.Reject = new DefaultHttpContext().Response;", true)]
    [InlineData("new StatusWriter()[404] = context.Response;", false)]
    [InlineData("context.Response.StatusCode = 404; new StatusWriter()[200] = context.Response;", true)]
    [InlineData("context.Response.StatusCode = 404; StatusWriter.Captured = context.Response;", false)]
    [InlineData("context.Response.StatusCode = 404; StatusWriter.Reference = context.Response;", false)]
    [InlineData("context.Response.StatusCode = 404; if (flag) StatusWriter.Reset = context.Response;", true)]
    [InlineData("if (flag) StatusWriter.Reject = context.Response;", true)]
    public async Task PaginationStatusFromSourceSetter(string statements, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage, bool flag)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{statements}}
                return Results.Empty;
            }

            private sealed class StatusWriter
            {
                private static HttpResponse? response;

                public static HttpResponse Reset { set => value.StatusCode = 200; }
                public static HttpResponse Reject { set => value.StatusCode = 404; }
                public static HttpResponse? Captured { private get; set; }
                public static ref HttpResponse? Reference => ref response;
                public HttpResponse this[int status] { set => value.StatusCode = status; }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
