using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "The selected return belongs to the invocation producing the result")]
    [InlineData("MakeResult", "_ = MakeResult(context, false);", true)]
    [InlineData("MakeResult", "_ = MakeResult(context, true);", false)]
    [InlineData("Forward", "_ = Forward(context, false);", true)]
    [InlineData("Forward", "_ = Forward(context, true);", false)]
    [InlineData("MakeResult", "_ = Forward(context, false);", true)]
    [InlineData("Forward", "_ = MakeResult(context, true);", false)]
    public async Task PaginationReturnedInvocation(string returned, string later, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                var result = {{returned}}(context, true);
                {{later}}
                return result;
            }

            private static IResult Forward(HttpContext context, bool reject) => MakeResult(context, reject);

            private static IResult MakeResult(HttpContext context, bool reject)
            {
                if (reject)
                {
                    Set(context, 404);
                    return Results.Empty;
                }

                Set(context, 200);
                return TypedResults.NoContent();
            }

            private static void Set(HttpContext context, int status) => context.Response.StatusCode = status;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }
}
