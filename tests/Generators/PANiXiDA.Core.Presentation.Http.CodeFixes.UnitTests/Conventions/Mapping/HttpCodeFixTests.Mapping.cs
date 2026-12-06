using PANiXiDA.Core.Presentation.Http.Tests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "The mediator fix reuses a proven mapper and preserves mediator argument binding")]
    [InlineData("var query = ListMapper.ToQuery(name: name);", "query", true)]
    [InlineData("", "new ListQuery(name)", true)]
    [InlineData("var query = ListMapper.ToQuery(name: name); _ = query;", "query", false)]
    [InlineData("var query = ListMapper.ToQuery(name: name); query = new ListQuery(name);", "query", false)]
    [InlineData("", "new ListQuery(name) { Name = name }", false)]
    public async Task MediatorFix(string before, string argument, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(string name, IMediator bus, CancellationToken cancellationToken)
            {
                {{before}}
                await bus.QueryAsync(query: {{argument}}, cancellationToken: cancellationToken);
                return TypedResults.NoContent();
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
        (await TextAsync(solution, endpoint)).ShouldContain("query: ListMapper.ToQuery(name: name)");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The mapper fix preserves evaluation order for a mutable mediator receiver")]
    [InlineData("", "ListMapper.ToQuery(ref bus)")]
    [InlineData("Action replace = () => bus = null!;", "ListMapper.ToQuery(replace)")]
    [InlineData("ref var alias = ref bus;", "ListMapper.ToQuery(ref alias)")]
    public async Task MapperFixPreservesMediatorReceiver(string before, string mapper)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(IMediator bus, CancellationToken cancellationToken)
            {
                {{before}}
                var query = {{mapper}};
                await bus.QueryAsync(query, cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(ref IMediator bus) { bus = null!; return new(); }
                internal static ListQuery ToQuery(Action replace) { replace(); return new(); }
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Direct mapper calls preserve the original arithmetic overflow context")]
    [InlineData("checked", false)]
    [InlineData("unchecked", false)]
    [InlineData("checked", true)]
    [InlineData("unchecked", true)]
    public async Task MediatorFixPreservesCheckedContext(string keyword, bool local)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var before = local ? $"var query = {keyword}(ListMapper.ToQuery(page: page + 1));" : "";
        var input = local ? "query" : $"{keyword}(new ListQuery(page + 1))";
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(int page, IMediator bus, CancellationToken cancellationToken)
            {
                {{before}}
                await bus.QueryAsync(query: {{input}}, cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(int Page) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(int page) => new(page);
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        var solution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await TextAsync(solution, endpoint)).ShouldContain($"query: {keyword}(ListMapper.ToQuery(page: page + 1))");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The mapper fix preserves conversions through differently typed message locals")]
    public async Task MapperFixRejectsConvertedLocal()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(string name, IMediator bus, CancellationToken cancellationToken)
            {
                await bus.QueryAsync(query: new ListQuery(name), cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>;
            internal sealed record WrappedQuery(string Name)
            {
                public static implicit operator WrappedQuery(ListQuery query) => new(query.Name);
                public static implicit operator ListQuery(WrappedQuery query) => new(query.Name.ToUpperInvariant());
            }
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string name)
                {
                    WrappedQuery query = new ListQuery(name);
                    return query;
                }
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The mediator fix recognizes equivalent property mapping in an existing mapper")]
    public async Task EquivalentRequestProperties()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle([AsParameters] ListRequest request, IMediator bus, CancellationToken cancellationToken)
            {
                await bus.QueryAsync(query: new ListQuery(request.Name, request.Page), cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListRequest(string Name, int Page);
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

        var solution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        (await TextAsync(solution, endpoint)).ShouldContain("query: ListMapper.ToQuery(request: request)");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }
}
