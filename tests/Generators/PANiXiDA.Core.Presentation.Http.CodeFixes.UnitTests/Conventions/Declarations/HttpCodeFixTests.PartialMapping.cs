using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Renaming a partial endpoint checks the metadata in the implementing Map declaration")]
    [InlineData("builder.Name", true)]
    [InlineData("GetType().Name", false)]
    public async Task EndpointRenameChecksPartialMap(string mappedName, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("List", "public partial void Map(EndpointMapBuilder builder);", modifiers: "internal sealed partial");
        var implementation = workspace.Add("Features/Widgets/Read/List/List.Mapping.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed partial class List
            {
                public partial void Map(EndpointMapBuilder builder) =>
                    builder.MapGet(builder.Route, TypedResults.NoContent).WithName({{mappedName}});
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        var document = workspace.Project.GetDocument(endpoint.Id)!;

        var actions = await HttpWorkspace.ActionsAsync(document, diagnostic);

        if (canFix)
        {
            var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await TextAsync(solution, implementation)).ShouldContain("WithName(builder.Name)");
            (await TextAsync(solution, implementation)).ShouldContain("partial class ListEndpoint");
            (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }
}
