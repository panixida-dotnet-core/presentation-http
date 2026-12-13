using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An empty result violates the page contract when the response is left at its default status")]
    [InlineData("TypedResults.Empty", "", true)]
    [InlineData("Results.Empty", "", true)]
    [InlineData("EmptyHttpResult.Instance", "", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Results.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    public async Task PaginationChecksEmptyResults(string empty, string response, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, HttpContext context, bool usePage)
            {
                if (usePage)
                {
                    return TypedResults.Ok(Page());
                }

                {{response}}
                return {{empty}};
            }
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "Only code executed by the handler can affect the status of its empty result")]
    [InlineData("TypedResults.Empty", "", true)]
    [InlineData("Results.Empty", "", true)]
    [InlineData("TypedResults.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Results.Empty", "context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("Results.Empty", "SetStatus();", false)]
    [InlineData("TypedResults.Empty", "SetStatusIndirectly();", false)]
    [InlineData("TypedResults.Empty", "NoStatus(usePage);", true)]
    [InlineData("Results.Empty", "setStatus();", false)]
    [InlineData("TypedResults.Empty", "Action alias = setStatus; alias();", false)]
    [InlineData("Results.Empty", "Action target = SetStatus; target();", false)]
    [InlineData("Results.Empty", "Action? missing = null; missing?.Invoke();", true)]
    [InlineData("TypedResults.Empty", "ApplyStatus(context);", false)]
    [InlineData("Results.Empty", "Action target = usePage ? SetStatus : SetStatus; target();", false)]
    [InlineData("TypedResults.Empty", "Action target = usePage ? setStatus : () => { }; target();", true)]
    [InlineData("TypedResults.Empty", "Action target = usePage ? () => { } : setStatus; target();", true)]
    [InlineData("TypedResults.Empty", "Action target = true ? setStatus : () => { }; target();", false)]
    [InlineData("TypedResults.Empty", "Action target = false ? () => { } : setStatus; target();", false)]
    [InlineData("Results.Empty", "Action target = usePage switch { true => setStatus, _ => SetStatus }; target();", false)]
    [InlineData("Results.Empty", "Action target = usePage switch { true => setStatus, _ => () => { } }; target();", true)]
    [InlineData("TypedResults.Empty", "Action? missing = null; (missing ?? setStatus)();", false)]
    public async Task PaginationIgnoresResponseChangesOutsideTheHandler(string empty, string response, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet("/page", Handle).Produces<PaginationResult<string>>();
                builder.MapGet("/other", (HttpContext context) =>
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return Results.Empty;
                });
            }

            private static IResult Handle([AsParameters] PaginationParameters parameters, HttpContext context, bool usePage)
            {
                if (usePage)
                {
                    return TypedResults.Ok((PaginationResult<string>)null!);
                }

                void SetStatus() => context.Response.StatusCode = StatusCodes.Status404NotFound;
                void SetStatusIndirectly() => SetStatus();
                Action setStatus = () => context.Response.StatusCode = StatusCodes.Status404NotFound;

                void NoStatus(bool again)
                {
                    if (again) NoStatus(false);
                }

                {{response}}
                return {{empty}};
            }

            private static void ApplyStatus(HttpContext context) =>
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
        if (hasDiagnostic)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/page");
        }
    }
}
