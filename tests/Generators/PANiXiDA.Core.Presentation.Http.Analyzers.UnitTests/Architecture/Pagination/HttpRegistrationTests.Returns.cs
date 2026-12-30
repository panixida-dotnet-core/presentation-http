using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Pagination pairs the declared page with results through local and conditional returns")]
    [InlineData("TypedResults.Ok(Page())", "(IResult)TypedResults.NotFound()")]
    [InlineData("(IResult)TypedResults.Ok(Page())", "TypedResults.NotFound()")]
    public async Task PaginationThroughReturnExpressions(string onSuccess, string onError)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).Produces(200, typeof(PaginationResult<ItemResponse>));
                builder.MapPost(builder.Route, HandleEmpty).Produces(201, typeof(PaginationResult<ItemResponse>));
            }

            private static async Task<IResult> Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, bool usePage)
            {
                var result = usePage ? {{onSuccess}} : {{onError}};
                return await Task.FromResult(result);
            }

            private static IResult HandleEmpty([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, int mode) => mode switch
            {
                0 => TypedResults.Ok(),
                _ => TypedResults.Ok(Page())
            };

            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP017");
        diagnostic.GetMessage().ShouldContain("HandleEmpty");
    }

    [Theory(DisplayName = "An untyped HTTP 200 branch violates the typed pagination contract")]
    [InlineData("Results.Ok(\"not a page\")")]
    [InlineData("Results.Ok(Page())")]
    [InlineData("ReadPage().ToHttpResult(onSuccess: Results.Ok)")]
    public async Task PaginationWithUntypedSuccess(string untyped)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, bool useTyped) =>
                useTyped ? TypedResults.Ok(Page()) : {{untyped}};
            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP017");
    }

    [Theory(DisplayName = "Pagination checks alternate HTTP 200 results and excludes other statuses")]
    [InlineData("TypedResults.Json(\"other\")", true)]
    [InlineData("TypedResults.Json(\"other\", statusCode: 200)", true)]
    [InlineData("Results.Json(\"other\", statusCode: null)", true)]
    [InlineData("Results.Json(\"other\", statusCode: 400)", false)]
    [InlineData("Results.Json(\"other\", statusCode: Environment.TickCount)", false)]
    [InlineData("TypedResults.Text(\"other\")", true)]
    [InlineData("TypedResults.StatusCode(200)", true)]
    [InlineData("TypedResults.StatusCode(404)", false)]
    [InlineData("TypedResults.Problem(statusCode: 200)", true)]
    [InlineData("TypedResults.Problem(statusCode: 422)", false)]
    [InlineData("TypedResults.Problem()", false)]
    [InlineData("Results.Problem(statusCode: 200)", true)]
    [InlineData("TypedResults.Problem(new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = StatusCodes.Status200OK })", true)]
    [InlineData("Results.Problem(problemDetails: new() { Status = 200 })", true)]
    [InlineData("TypedResults.Problem(new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = 422 })", false)]
    [InlineData("Results.Problem(new Microsoft.AspNetCore.Mvc.ProblemDetails())", false)]
    [InlineData("Results.Problem(new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = Environment.TickCount })", false)]
    [InlineData("""Results.Problem(new Microsoft.AspNetCore.Mvc.ProblemDetails { Title = "Problem" })""", false)]
    [InlineData("TypedResults.Problem(new CustomProblem { Status = 200 })", false)]
    [InlineData("Results.ValidationProblem(new System.Collections.Generic.Dictionary<string, string[]>(), statusCode: 200)", true)]
    [InlineData("""Results.Content("other", statusCode: 200)""", true)]
    [InlineData("""TypedResults.Content("other", statusCode: 201)""", false)]
    [InlineData("TypedResults.Bytes(new byte[] { 1 })", true)]
    [InlineData("TypedResults.File(new byte[] { 1 })", true)]
    [InlineData("""TypedResults.PhysicalFile("/export")""", true)]
    [InlineData("TypedResults.Stream(new System.IO.MemoryStream())", true)]
    [InlineData("TypedResults.StatusCode(Environment.TickCount)", false)]
    public async Task PaginationChecksAlternateStatus(string alternate, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, bool usePage) =>
                usePage ? TypedResults.Ok(Page()) : {{alternate}};
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal sealed class CustomProblem : Microsoft.AspNetCore.Mvc.ProblemDetails { public new int? Status { get; init; } }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "Pagination inspects typed result values and both sides of null coalescing")]
    [InlineData("CachedPage ?? TypedResults.Ok(Page())", false)]
    [InlineData("CachedOther() ?? TypedResults.Ok(Page())", true)]
    [InlineData("(IResult?)CachedProperty ?? TypedResults.Ok(Page())", true)]
    [InlineData("(IResult?)CachedField ?? TypedResults.Ok(Page())", true)]
    [InlineData("StoredPage", false)]
    public async Task PaginationThroughCoalescing(string response, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static Ok<PaginationResult<ItemResponse>>? CachedPage => null;
            private static Ok<string>? CachedProperty => TypedResults.Ok("other");
            private static readonly Ok<string>? CachedField = TypedResults.Ok("other");
            private static Ok<PaginationResult<ItemResponse>> StoredPage => TypedResults.Ok(Page());
            private static IResult? CachedOther() => Environment.TickCount > 0 ? null : TypedResults.Ok("other");
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => {{response}};
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }
}
