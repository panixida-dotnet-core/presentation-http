using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string ResetResponse = "context.Response.StatusCode = 200;";

    [Theory(DisplayName = "A bound switch operand determines which response status writes can run")]
    [InlineData("int", "404", "code", "case 404: " + RejectResponse + " break; default: " + ResetResponse + " break;", false)]
    [InlineData("int", "200", "code", "case 404: " + RejectResponse + " break; default: " + ResetResponse + " break;", true)]
    [InlineData("string", "\"missing\"", "code", "case \"missing\": " + RejectResponse + " break; default: " + ResetResponse + " break;", false)]
    [InlineData("string?", "null", "code", "case null: " + RejectResponse + " break; default: " + ResetResponse + " break;", false)]
    [InlineData("bool", "true", "!code", "case false: " + RejectResponse + " break; default: " + ResetResponse + " break;", false)]
    [InlineData("int", "404", "(code)", "case 404: " + RejectResponse + " break; default: " + ResetResponse + " break;", false)]
    [InlineData("int", "500", "code", "case 404: " + RejectResponse + " break;", true)]
    [InlineData("int", "500", "code", "case 404: " + ResetResponse + " break;", false, RejectResponse)]
    [InlineData("ResponseCodeRequest", "ResponseCodeRequest.Missing", "code", "case ResponseCodeRequest.Missing: " + RejectResponse + " break; default: " + ResetResponse + " break;", false)]
    public async Task PaginationWithBoundResponseSwitch(string type, string argument, string expression, string sections, bool invalid, string initialStatus = "")
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, HttpContext context, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                Apply(context, {{argument}});
                return Results.Empty;
            }

            private static void Apply(HttpContext context, {{type}} code)
            {
                {{initialStatus}}
                switch ({{expression}}) { {{sections}} }
            }

            private enum ResponseCodeRequest { Ok = 200, Missing = 404 }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "An invalid switch section cannot establish a non-200 response")]
    [InlineData("switch (Environment.TickCount) { default: }", "CS8070")]
    [InlineData("switch (true) { case 0: break; default: break; }", "CS0029")]
    public async Task PaginationWithIncompleteResponseSwitch(string selection, string compilerError)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{selection}}
                return Results.Empty;
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project, compilerError)).ShouldHaveSingleItem().Id.ShouldBe("PHTTP017");
    }
}
