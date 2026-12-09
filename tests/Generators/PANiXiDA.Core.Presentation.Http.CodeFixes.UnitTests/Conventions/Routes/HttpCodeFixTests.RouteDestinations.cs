using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    private const string DefaultDestination = "internal sealed class ListEndpoint";
    private const string PublicRouteName = """public string Name => "List";""";

    [Theory(DisplayName = "Typed route fixes require a constructible destination and the actual contract property")]
    [InlineData(DefaultDestination, PublicRouteName, "", true)]
    [InlineData("internal sealed class ListEndpoint<T>", PublicRouteName, "", false)]
    [InlineData("file sealed class ListEndpoint", PublicRouteName, "", false)]
    [InlineData("internal sealed class List", PublicRouteName, "", false)]
    [InlineData(DefaultDestination, "public string Name => Environment.MachineName;", "", false)]
    [InlineData(DefaultDestination, PublicRouteName, "public required int Count;", false)]
    [InlineData(DefaultDestination, PublicRouteName, "public required int Count { get; init; }", false)]
    [InlineData(DefaultDestination, PublicRouteName, "public event Action? Updating;", true)]
    [InlineData(DefaultDestination, PublicRouteName, "private int count;", true)]
    [InlineData(DefaultDestination, PublicRouteName, "private readonly int count = 1;", true)]
    [InlineData(DefaultDestination, PublicRouteName, "public event Action? Updating = null;", true)]
    [InlineData(DefaultDestination, PublicRouteName, "public event Action? Updating = static () => { };", false)]
    [InlineData(DefaultDestination, """string IEndpoint.Name => "List"; public string Name => "Wrong";""", "", false)]
    [InlineData(DefaultDestination, PublicRouteName, "", false, "Parent, ")]
    public async Task RouteDestinationShape(string declaration, string name, string members, bool canFix, string baseType = "")
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", $$"""
            using Sample.Presentation.Features.Widgets;
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal enum FilterMode { Single }
            internal class Parent;
            {{declaration}} : {{baseType}}IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Summary => "List widgets";
                {{name}}
                {{members}}
                {{SimpleMap}}
            }
            """);
        var source = workspace.AddEndpoint("CreateEndpoint", """
            public void Map(EndpointMapBuilder builder) { }
            private static IResult Handle() => TypedResults.CreatedAtRoute(routeName: "List");
            """, scenario: "Create", side: "Write");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).Single(item => item.Id == RouteNameDiagnostic);

        var actions = await HttpWorkspace.ActionsAsync(source, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, source)).ShouldContain("ListEndpoint().Name");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(source.Project.Id)!)).ShouldBeEmpty();
    }
}
