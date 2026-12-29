using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An empty result uses the response effects of its selected result branch")]
    [InlineData("return usePage ? TypedResults.Ok(Page()) : EmptyWithStatus(context, 404);", false)]
    [InlineData("return usePage ? EmptyWithStatus(context, 404) : TypedResults.Ok(Page());", false)]
    [InlineData("return usePage ? TypedResults.Ok(Page()) : EmptyWithStatus(context, 200);", true)]
    [InlineData("return usePage ? TypedResults.Ok(Page()) : (reject ? EmptyWithStatus(context, 404) : Results.Empty);", true)]
    [InlineData("return usePage ? TypedResults.Ok(Page()) : (reject ? EmptyWithStatus(context, 404) : EmptyWithStatus(context, 400));", false)]
    [InlineData("IResult result = usePage ? TypedResults.Ok(Page()) : EmptyWithStatus(context, 404); return result;", false)]
    [InlineData("IResult result = usePage ? TypedResults.Ok(Page()) : EmptyWithStatus(context, 404); context.Response.StatusCode = 200; return result;", true)]
    [InlineData("context.Response.StatusCode = 404; return usePage ? PageWithStatus(context, 200) : Results.Empty;", false)]
    [InlineData("return usePage switch { true => TypedResults.Ok(Page()), false => EmptyWithStatus(context, 404) };", false)]
    [InlineData("return usePage switch { true => TypedResults.Ok(Page()), false => EmptyWithStatus(context, 200) };", true)]
    [InlineData("context.Response.StatusCode = 404; return usePage switch { true => PageWithStatus(context, 200), false => Results.Empty };", false)]
    [InlineData("return (usePage ? (IResult?)TypedResults.Ok(Page()) : null) ?? EmptyWithStatus(context, 404);", false)]
    [InlineData("return (usePage ? (IResult?)TypedResults.Ok(Page()) : null) ?? EmptyWithStatus(context, 200);", true)]
    [InlineData("context.Response.StatusCode = 404; return (usePage ? (IResult?)Results.Empty : null) ?? PageWithStatus(context, 200);", false)]
    public async Task PaginationUsesSelectedResultBranch(string body, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage, bool reject)
            {
                {{body}}
            }

            private static IResult EmptyWithStatus(HttpContext context, int status)
            {
                context.Response.StatusCode = status;
                return Results.Empty;
            }

            private static IResult PageWithStatus(HttpContext context, int status)
            {
                context.Response.StatusCode = status;
                return TypedResults.Ok(Page());
            }

            private static PaginationResult<string> Page() => throw new NotImplementedException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }

    [Fact(DisplayName = "An unresolved switch target does not prove the response status")]
    public async Task PaginationHandlesUnresolvedSwitchTarget()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage, int choice)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                context.Response.StatusCode = 404;
                switch (choice)
                {
                    case 0: goto case 1;
                    default: break;
                }

                return Results.Empty;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0159", "CS0163");

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(["PHTTP017"]);
    }
}
