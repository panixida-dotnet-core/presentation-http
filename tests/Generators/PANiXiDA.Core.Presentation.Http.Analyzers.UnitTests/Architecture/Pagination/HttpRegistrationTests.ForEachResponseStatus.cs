using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Only guaranteed foreach iterations establish the response status")]
    [InlineData("foreach (var item in new[] { 0 }) context.Response.StatusCode = StatusCodes.Status404NotFound;", false)]
    [InlineData("int[] values = [0]; foreach (var item in values) SetStatus();", false)]
    [InlineData("foreach (var (key, value) in new[] { (0, 0) }) SetStatus();", false)]
    [InlineData("foreach (var item in new int[0]) SetStatus();", true)]
    [InlineData("foreach (var item in (skip ? new[] { 0 } : Array.Empty<int>())) SetStatus();", true)]
    [InlineData("foreach (var item in new[] { 0 }) { if (skip) break; SetStatus(); }", true)]
    [InlineData("foreach (var item in new[] { 0 }) { if (skip) continue; SetStatus(); }", true)]
    [InlineData("foreach (var item in new[] { 0 }) { if (false) continue; SetStatus(); }", false)]
    [InlineData("foreach (var item in new[] { 0 }) { foreach (var nested in new[] { 0 }) continue; SetStatus(); }", false)]
    [InlineData("try { foreach (CheckedItem item in new[] { 0 }) SetStatus(); } catch (InvalidOperationException) { }", true)]
    [InlineData("await foreach (var item in Items()) SetStatus();", true, true)]
    public async Task PaginationStatusFromForEach(string loop, bool hasDiagnostic, bool asynchronous = false)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet("/page", Handle).Produces<PaginationResult<string>>();

            private readonly struct CheckedItem
            {
                public static implicit operator CheckedItem(int value) => throw new InvalidOperationException();
            }

            private static async System.Collections.Generic.IAsyncEnumerable<int> Items()
            {
                await Task.CompletedTask;
                yield break;
            }

            private static {{(asynchronous ? "async Task<IResult>" : "IResult")}} Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting,
                HttpContext context, bool usePage, bool skip)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);

                void SetStatus() => context.Response.StatusCode = StatusCodes.Status404NotFound;

                {{loop}}
                return Results.Empty;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
