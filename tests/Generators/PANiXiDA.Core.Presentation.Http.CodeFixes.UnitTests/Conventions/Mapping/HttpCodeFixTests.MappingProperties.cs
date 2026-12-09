using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "The mediator fix requires equivalent property reads from the same stable request")]
    [InlineData("sealed record ListRequest(string Name, int Page);", "", "request.Name, request.Page", "request")]
    [InlineData("sealed class ListRequest { public string Name { get; } = string.Empty; public int Page { get; } }",
        "var copy = request;", "copy.Name, copy.Page", "copy")]
    [InlineData("class ListRequest { public virtual string Name { get; } = string.Empty; public int Page { get; } }",
        "", "request.Name, request.Page", null)]
    [InlineData("sealed class ListRequest { public string Name => Environment.MachineName; public int Page { get; } }",
        "", "request.Name, request.Page", null)]
    [InlineData("sealed class ListRequest { public string Name { get => Environment.MachineName; } public int Page { get; } }",
        "", "request.Name, request.Page", null)]
    [InlineData("sealed class ListRequest { public string Name { init; get; } = string.Empty; public int Page { get; } }",
        "", "request.Name, request.Page", "request")]
    [InlineData("sealed record ListRequest(string Name, int Page);", "var copy = request;", "request.Name, copy.Page", null)]
    [InlineData("sealed record ListRequest(string Name, int Page);", "ref var copy = ref request;", "copy.Name, copy.Page", null)]
    [InlineData("sealed record ListRequest(string Name, int Page);", "", "Cached.Name, Cached.Page", null)]
    [InlineData("sealed record ListRequest(string Name, int Page);", "", "Page: request.Page, Name: request.Name", null)]
    public async Task EquivalentRequestProperties(string requestType, string before, string arguments, string? receiver)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static ListRequest Cached => throw new NotSupportedException();
            private static async Task<IResult> Handle([AsParameters] ListRequest request, IMediator bus, CancellationToken cancellationToken)
            {
                {{before}}
                await bus.QueryAsync(query: new ListQuery({{arguments}}), cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal {{requestType}}
            internal sealed record ListQuery(string Name, int Page) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(ListRequest request)
                {
                    var target = new ListQuery(request.Name, request.Page);
                    return target;
                }
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        var actions = await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);
        if (receiver is null)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldContain($"query: ListMapper.ToQuery(request: {receiver})");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The mediator fix preserves a request read through an in parameter")]
    public async Task PassesRequestByReference()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(EndpointClass, """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            private static Task<Result> Dispatch(IMediator bus, in ListRequest request, CancellationToken token) =>
                bus.QueryAsync(new ListQuery(request.Name, request.Page), token);
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListRequest(string Name, int Page);
            internal sealed record ListQuery(string Name, int Page) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(ListRequest request) => new(request.Name, request.Page);
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }
}
