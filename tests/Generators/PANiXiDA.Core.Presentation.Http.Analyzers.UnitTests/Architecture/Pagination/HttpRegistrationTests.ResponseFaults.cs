using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string RejectResponse = "context.Response.StatusCode = 404;";

    [Theory(DisplayName = "A nested fault can bypass a response write before an unobserved task completes")]
    [InlineData("Check(); " + RejectResponse, "try { Fail(); } catch { throw; }", true)]
    [InlineData("try { Check(); " + RejectResponse + " } catch { }", "Fail();", true)]
    [InlineData("try { Check(); } catch (ArgumentException) { } " + RejectResponse, "Fail();", true)]
    [InlineData("try { Check(); } catch when (false) { } " + RejectResponse, "Fail();", true)]
    [InlineData("Check(); " + RejectResponse, "try { Fail(); } catch { }", false)]
    [InlineData("_ = nameof(Check); " + RejectResponse, "Fail();", false)]
    [InlineData("try { Check(); } finally { " + RejectResponse + " }", "Fail();", false)]
    public async Task PaginationChecksNestedResponseFaults(string writeStatus, string validate, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();

            private static async Task<IResult> Handle([AsParameters] PaginationParameters parameters, HttpContext context, bool usePage)
            {
                if (usePage)
                {
                    return TypedResults.Ok(Page());
                }

                _ = ApplyStatus(context);
                await Task.CompletedTask;
                return Results.Empty;
            }

            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();

            private static async Task ApplyStatus(HttpContext context)
            {
                {{writeStatus}}
                await Task.CompletedTask;
            }

            private static void Check()
            {
                {{validate}}
            }

            private static void Fail() => throw new InvalidOperationException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? [HttpDiagnosticIds.Pagination] : []);
    }
}
