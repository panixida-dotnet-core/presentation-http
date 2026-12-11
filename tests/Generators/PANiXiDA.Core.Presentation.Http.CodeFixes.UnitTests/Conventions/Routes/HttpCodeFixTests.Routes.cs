using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "CreatedAtRoute uses a typed name only for a unique destination that can be constructed safely")]
    [InlineData(false, "", "TypedResults")]
    [InlineData(false, "", "Results")]
    [InlineData(true, "", "TypedResults")]
    [InlineData(false, "static ListEndpoint() => throw new InvalidOperationException();", "TypedResults")]
    [InlineData(false, "private State Value { get; } = 1; private sealed class State { public static implicit operator State(int value) => throw new InvalidOperationException(); }", "TypedResults")]
    public async Task TypedRouteFix(bool duplicate, string initializer, string results)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", SimpleMap + "\n" + initializer);
        if (duplicate)
        {
            workspace.AddEndpoint("ListEndpoint", SimpleMap, scenario: "Second");
        }

        var creator = workspace.AddEndpoint("CreateEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static IResult Handle() => {{results}}.CreatedAtRoute(routeName: "List");
            """, scenario: "Create", side: "Write");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        var actions = await HttpWorkspace.ActionsAsync(creator, diagnostic);

        diagnostic.Id.ShouldBe("PHTTP012");
        if (duplicate || initializer.Length != 0)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, creator)).ShouldContain("Endpoint().Name");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(creator.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The route fix preserves the effective registration name")]
    [InlineData(".WithName(\"List\")", true)]
    [InlineData(".WithName(\"Other\")", false)]
    [InlineData(".WithName(\"List\").WithName(\"List\")", false)]
    [InlineData(".WithName(Environment.GetEnvironmentVariable(\"ROUTE\")!)", false)]
    [InlineData(".WithMetadata(new RouteNameMetadata(\"List\"))", true)]
    [InlineData(".WithMetadata(\"marker\")", true)]
    [InlineData(".WithMetadata(new RouteNameMetadata(\"Other\"))", false)]
    [InlineData(".WithMetadata(new RouteNameMetadata(GetType().Name))", false)]
    [InlineData(".WithMetadata(new EndpointNameMetadata(\"Other\"))", true)]
    [InlineData(".WithMetadata(new RouteNameMetadata(\"List\")).WithName(\"Other\")", false)]
    [InlineData(".WithMetadata(new object())", false)]
    public async Task TypedRouteWithExplicitName(string conventions, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", SimpleMap.Replace("Handler);", $"Handler){conventions};", StringComparison.Ordinal));
        var creator = workspace.AddEndpoint("CreateEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static IResult Handle() => TypedResults.CreatedAtRoute(0, "List");
            """, scenario: "Create", side: "Write");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP012");
        var actions = await HttpWorkspace.ActionsAsync(creator, diagnostic);

        if (canFix)
        {
            var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            var updated = await TextAsync(solution, creator);
            updated.ShouldContain("routeName: new ");
            updated.ShouldContain("ListEndpoint().Name");
            (await HttpWorkspace.AnalyzeAsync(solution.GetProject(creator.Project.Id)!)).ShouldBeEmpty();
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }

    [Theory(DisplayName = "The route fix is withheld when destination construction or naming cannot be proven safe")]
    [InlineData("public ListEndpoint() { }", ".WithName(\"List\")")]
    [InlineData("private readonly string name = Environment.MachineName;", "")]
    [InlineData("", ".WithName(\"Create\")")]
    public async Task UnknownOrEffectfulRouteDestination(string member, string conventions)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint",
            member + "\n" + SimpleMap.Replace("Handler);", $"Handler){conventions};", StringComparison.Ordinal));
        var routeName = conventions.Contains("Create", StringComparison.Ordinal) ? "Create" : "List";
        var creator = workspace.AddEndpoint("CreateEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { }
            private static IResult Handle() => TypedResults.CreatedAtRoute(routeName: "{{routeName}}");
            """, scenario: "Create", side: "Write");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP012");
        (await HttpWorkspace.ActionsAsync(creator, diagnostic)).ShouldBeEmpty();
    }
}
