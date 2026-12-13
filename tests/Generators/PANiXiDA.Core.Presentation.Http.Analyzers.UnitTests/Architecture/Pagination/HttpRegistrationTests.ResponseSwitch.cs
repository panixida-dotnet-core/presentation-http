using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An invalid switch section cannot establish a non-200 response")]
    [InlineData("switch (Environment.TickCount) { default: }", "CS8070")]
    [InlineData("switch (true) { case 0: break; default: break; }", "CS0029")]
    public async Task PaginationWithIncompleteResponseSwitch(string selection, string compilerError)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{selection}}
                return Results.Empty;
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project, compilerError)).ShouldHaveSingleItem().Id.ShouldBe("PHTTP017");
    }
}
