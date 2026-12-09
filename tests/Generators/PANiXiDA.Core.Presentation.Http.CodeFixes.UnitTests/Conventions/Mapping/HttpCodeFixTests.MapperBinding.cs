using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Inlining requires a mediator receiver that cannot be rebound through a reference")]
    [InlineData("var receiver = bus;", "", "receiver", true)]
    [InlineData("var receiver = bus; Touch((receiver));", "", "receiver", true)]
    [InlineData("ref var receiver = ref bus;", "", "receiver", false)]
    [InlineData("Touch((bus));", "", "bus", true)]
    [InlineData("TouchRef(ref bus);", "", "bus", false)]
    [InlineData("_ = __makeref(bus);", "", "bus", false)]
    [InlineData("var source = new Receiver(bus);", "", "source.Bus", false)]
    [InlineData("", "Task<Result> Dispatch() { var query = ListMapper.ToQuery(name); return bus.QueryAsync(query, token); } return Dispatch();", "", false)]
    [InlineData("", "", "bus", false, "ref ")]
    public async Task MapperReceiverBinding(string setup, string body, string receiver, bool canFix, string byReference = "")
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var dispatch = body.Length == 0 ? $"var query = ListMapper.ToQuery(name); return {receiver}.QueryAsync(query, token);" : body;
        var document = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            private sealed record Receiver(IMediator Bus);
            private static void Touch(IMediator value) { }
            private static void TouchRef(ref IMediator value) { }
            private static Task<Result> Handle({{byReference}}IMediator bus, string name, CancellationToken token)
            {
                {{setup}}
                {{dispatch}}
            }
            """);
        workspace.Add("Features/Widgets/Read/List/Mapper.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(string Name) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string name) => new(name);
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(MapperDiagnostic);

        var actions = await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(document.Id)!, diagnostic);

        if (canFix)
        {
            var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await TextAsync(solution, document)).ShouldContain("QueryAsync(ListMapper.ToQuery(name), token)");
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }

    [Theory(DisplayName = "Construction is replaced only when the proposed mapper call binds to the equivalent overload")]
    [InlineData("", true)]
    [InlineData("internal static ListQuery ToQuery(string name) => throw new NotSupportedException();", false)]
    public async Task EquivalentConstructorOverload(string overload, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var document = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static Task<Result> Handle(IMediator bus, string name, CancellationToken token) =>
                bus.QueryAsync(new ListQuery(name), token);
            """);
        workspace.Add("Features/Widgets/Read/List/Mapper.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery(object Name) : IQuery<Result>;
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(object name) { return new ListQuery(name); }
                {{overload}}
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        var actions = await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(document.Id)!, diagnostic);

        actions.Count.ShouldBe(canFix ? 1 : 0);
    }
}
