using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Pagination classifies results using the types bound to a generic helper at the call site")]
    [InlineData("IResult", "Identity(TypedResults.Ok(Page()))", false)]
    [InlineData("IResult", "Identity((Results<Ok<PaginationResult<ItemResponse>>, NotFound>)TypedResults.Ok(Page()))", false)]
    [InlineData("Task<Ok<PaginationResult<ItemResponse>>>", "Carry(Task.FromResult(TypedResults.Ok(Page())))", false)]
    [InlineData("ValueTask<Ok<PaginationResult<ItemResponse>>>", "Carry(ValueTask.FromResult(TypedResults.Ok(Page())))", false)]
    [InlineData("IResult", "Identity(TypedResults.Ok(\"wrong\"))", true)]
    public async Task GenericIdentityResults(string returnType, string response, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static {{returnType}} Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => {{response}};
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            private static T Identity<T>(T result) where T : IResult => result;
            private static T Carry<T>(T result) => result;
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }
}
