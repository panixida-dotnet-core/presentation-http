using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Mapped page handlers require the Core sorting parameter, including lambdas and private methods")]
    [InlineData("Handle", "", true)]
    [InlineData("Handle", ", string sorting", true)]
    [InlineData("Handle", ", in SortingParameters sorting", true)]
    [InlineData("Handle", ", Foreign.SortingParameters sorting", true)]
    [InlineData("Handle", ", SortingParameters sorting", false)]
    [InlineData("(PaginationParameters paging) => Page()", "", true)]
    [InlineData("(SortingParameters sorting, PaginationParameters paging) => Page()", "", false)]
    public async Task PaginationRequiresSortingOnMappedHandler(string handler, string extra, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Foreign.cs", "namespace Foreign; public sealed class SortingParameters;");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, {{handler}}).Produces<PaginationResult<string>>();
            }

            private static IResult Handle(PaginationParameters paging{{extra}}) => Page();
            private static IResult Page() => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Count(diagnostic => diagnostic.Id == HttpDiagnosticIds.Pagination).ShouldBe(invalid ? 1 : 0);
    }

    [Fact(DisplayName = "Sorting alone does not require a page or affect a separate paging helper")]
    public async Task SortingWithoutPagination()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static IResult Handle(SortingParameters sorting) => TypedResults.NoContent();
            private static int Offset(PaginationParameters paging) => paging.Skip;
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
