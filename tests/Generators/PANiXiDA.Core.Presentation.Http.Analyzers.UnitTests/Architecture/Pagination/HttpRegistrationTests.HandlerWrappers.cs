using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "The returned handler reads the callback captured from the factory invocation")]
    [InlineData("Handle", PageOk, false)]
    [InlineData("Handle", OtherOk, true)]
    [InlineData("paging => " + PageOk, PageOk, false)]
    [InlineData("DynamicHandler", PageOk, true)]
    public async Task PaginationInForwardingHandler(string handler, string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Wrap({{handler}})).Produces<PaginationResult<string>>();

            private static Func<PaginationParameters, IResult> Wrap(Func<PaginationParameters, IResult> next) =>
                paging => next(paging);

            private static IResult Handle(PaginationParameters paging) => {{result}};
            private static Func<PaginationParameters, IResult> DynamicHandler => Handle;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }
}
