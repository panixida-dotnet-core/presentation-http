using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    private const string LocalQuery = "var query = ListMapper.ToQuery(name);";
    private const string ReturnQuery = "return await bus.QueryAsync(query, cancellationToken);";

    [Theory(DisplayName = "Inlining a local mapper preserves the enclosing statement and evaluation order")]
    [InlineData(LocalQuery, ReturnQuery, true)]
    [InlineData(LocalQuery, "var result = await bus.QueryAsync(query, cancellationToken); return result;", true)]
    [InlineData(LocalQuery, "Result result = await bus.QueryAsync(query, cancellationToken), other = result; return other;", false)]
    [InlineData(LocalQuery, "for (Result result = await bus.QueryAsync(query, cancellationToken);;) return result;", false)]
    [InlineData(LocalQuery, "return await bus.QueryAsync(query, cancellationToken).ConfigureAwait(false);", false)]
    [InlineData(LocalQuery, "Console.WriteLine(name); " + ReturnQuery, false)]
    [InlineData(LocalQuery, "return await bus.QueryAsync(cancellationToken: cancellationToken, query: query);", false)]
    [InlineData("var /* query */ query = ListMapper.ToQuery(name);", ReturnQuery, false)]
    [InlineData("ListQuery query = ListMapper.ToQuery(name), another = new(name);", ReturnQuery, false)]
    [InlineData("var query = new ListQuery(name);", ReturnQuery, false)]
    public async Task MapperInliningStatement(string declaration, string dispatch, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<Result> Handle(string name, IMediator bus, CancellationToken cancellationToken)
            {
                {{declaration}}
                {{dispatch}}
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string name) => new(name);
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PANHTTP013");

        var actions = await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        var updated = await TextAsync(solution, endpoint);
        updated.ShouldContain("bus.QueryAsync(ListMapper.ToQuery(name), cancellationToken)");
        updated.ShouldNotContain("var query =");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }
}
