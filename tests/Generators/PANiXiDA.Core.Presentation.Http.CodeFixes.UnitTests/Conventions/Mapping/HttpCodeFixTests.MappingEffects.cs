using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "The mapper fix preserves disposal of message locals")]
    [InlineData("using")]
    [InlineData("await using")]
    public async Task MapperFixPreservesDisposal(string disposal)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static async Task<IResult> Handle(IMediator bus, CancellationToken cancellationToken)
            {
                {{disposal}} var query = ListMapper.ToQuery();
                await bus.QueryAsync(query: query, cancellationToken: cancellationToken);
                return TypedResults.NoContent();
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed class ListQuery : IQuery<Result>, IDisposable, IAsyncDisposable
            {
                public void Dispose() { }
                public ValueTask DisposeAsync() => ValueTask.CompletedTask;
            }
            internal static class ListMapper
            {
                internal static ListQuery ToQuery() => new();
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A mapper that disposes its result cannot replace a message constructor")]
    public async Task MapperFixRejectsDisposingMapper()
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
            internal sealed record ListQuery(string Name) : IQuery<Result>, IDisposable
            {
                public void Dispose() { }
            }
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string name)
                {
                    using var query = new ListQuery(name);
                    return query;
                }
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The mapper fix does not introduce initialization or synchronization side effects")]
    [InlineData("static ListMapper() => throw new InvalidOperationException();")]
    [InlineData("private static readonly string State = Environment.MachineName;")]
    [InlineData("[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]")]
    public async Task MapperFixPreservesTypeInitialization(string declaration)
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
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>;
            internal static class ListMapper
            {
                {{declaration}}
                internal static ListQuery ToQuery(string name) => new(name);
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP013");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }
}
