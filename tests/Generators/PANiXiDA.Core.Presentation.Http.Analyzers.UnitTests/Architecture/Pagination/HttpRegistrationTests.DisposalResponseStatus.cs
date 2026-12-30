using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Disposal may change an empty result's status at scope exit")]
    [InlineData("SetNotFound(); using (new Reset(context.Response)) { }", true)]
    [InlineData("using (new Reset(context.Response)) { SetNotFound(); }", true)]
    [InlineData("SetNotFound(); using (new Reset(context.Response)) { return Results.Empty; }", true)]
    [InlineData("using (new Reset(context.Response)) { } SetNotFound();", false)]
    [InlineData("SetNotFound(); return Results.Empty; using var resource = new Reset(context.Response);", false)]
    [InlineData("using var resource = new Reset(context.Response); SetNotFound();", true)]
    [InlineData("{ using var resource = new Reset(context.Response); } SetNotFound();", false)]
    [InlineData("SetNotFound(); using (new Reset(new DefaultHttpContext().Response)) { }", false)]
    [InlineData("SetNotFound(); using (new FieldReset(context.Response)) { }", true)]
    [InlineData("SetNotFound(); using ((Reset?)null) { }", false)]
    [InlineData("SetNotFound(); if (skip) using (new Reset(context.Response)) { }", true)]
    [InlineData("SetNotFound(); try { using (new Reset(context.Response)) { } throw new InvalidOperationException(); } catch (InvalidOperationException) { }", true)]
    [InlineData("SetNotFound(); try { using var resource = new Reset(context.Response); throw new InvalidOperationException(); } catch (InvalidOperationException) { }", true)]
    [InlineData("using (new NotFound(context.Response)) { }", false)]
    [InlineData("using (new NotFound(new DefaultHttpContext().Response)) { }", true)]
    [InlineData("using (LoadNotFound(context.Response)) { }", true)]
    [InlineData("if (skip) using (new NotFound(context.Response)) { }", true)]
    [InlineData("foreach (var item in (skip ? new[] { 0 } : Array.Empty<int>())) using (new NotFound(context.Response)) { }", true)]
    [InlineData("_ = SetLater(); async Task SetLater() { await Task.Delay(1); using (new NotFound(context.Response)) { } }", true)]
    [InlineData("using var first = new Reset(context.Response); using var second = new NotFound(context.Response);", true)]
    [InlineData("using var first = new NotFound(context.Response); using var second = new Reset(context.Response);", false)]
    [InlineData("await using var resource = new AsyncReset(context.Response); SetNotFound();", true, true)]
    [InlineData("await using (new AsyncNotFound(context.Response)) { }", false, true)]
    public async Task PaginationStatusFromDisposal(string statements, bool hasDiagnostic, bool asynchronous = false)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet("/page", Handle).Produces<PaginationResult<string>>();

            private static {{(asynchronous ? "async Task<IResult>" : "IResult")}} Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting,
                HttpContext context, bool usePage, bool skip)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);

                void SetNotFound() => context.Response.StatusCode = StatusCodes.Status404NotFound;

                {{statements}}
                return Results.Empty;
            }

            private sealed class Reset(HttpResponse response) : IDisposable
            {
                public void Dispose() => response.StatusCode = StatusCodes.Status200OK;
            }

            private sealed class FieldReset : IDisposable
            {
                private readonly HttpResponse response;

                public FieldReset(HttpResponse response) => this.response = response;

                public void Dispose() => response.StatusCode = StatusCodes.Status200OK;
            }

            private sealed class NotFound(HttpResponse response) : IDisposable
            {
                public void Dispose() => response.StatusCode = StatusCodes.Status404NotFound;
            }

            private static extern NotFound? LoadNotFound(HttpResponse response);

            private sealed class AsyncReset(HttpResponse response) : IAsyncDisposable
            {
                public async ValueTask DisposeAsync()
                {
                    await Task.Delay(1);
                    response.StatusCode = StatusCodes.Status200OK;
                }
            }

            private sealed class AsyncNotFound(HttpResponse response) : IAsyncDisposable
            {
                public async ValueTask DisposeAsync()
                {
                    await Task.Delay(1);
                    response.StatusCode = StatusCodes.Status404NotFound;
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
