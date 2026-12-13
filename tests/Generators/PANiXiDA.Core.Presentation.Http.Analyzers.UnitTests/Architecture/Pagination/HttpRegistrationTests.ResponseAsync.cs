using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A response status after suspension requires the helper to be awaited")]
    [InlineData("_ = SetAfterAwait(context, new TaskCompletionSource().Task);", true)]
    [InlineData("await Task.CompletedTask; _ = SetAfterAwait(context, new TaskCompletionSource().Task);", true)]
    [InlineData("_ = SetBeforeAwait(context, new TaskCompletionSource().Task);", false)]
    [InlineData("await SetAfterAwait(context, Task.CompletedTask);", false)]
    [InlineData("await SetAfterAwait(context, Task.CompletedTask).ConfigureAwait(false);", false)]
    [InlineData("var pending = SetAfterAwait(context, Task.CompletedTask); await pending;", false)]
    [InlineData("var pending = SetAfterAwait(context, Task.CompletedTask); await pending.ConfigureAwait(false);", false)]
    [InlineData("var pending = SetAfterAwait(context, new TaskCompletionSource().Task); if (Environment.TickCount > 0) await pending;", true)]
    public async Task PaginationFromAsyncResponseSetter(string apply, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static async Task<IResult> Handle(PaginationParameters parameters, HttpContext context, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{apply}}
                return Results.Empty;
            }

            private static async Task SetAfterAwait(HttpContext context, Task ready)
            {
                await ready;
                context.Response.StatusCode = 404;
            }

            private static async Task SetBeforeAwait(HttpContext context, Task ready)
            {
                context.Response.StatusCode = 404;
                await ready;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }
}
