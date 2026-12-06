using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Renaming an endpoint preserves route, name and summary specified in its registrations")]
    [InlineData("""builder.MapGet("/list", Handler).WithName("List").WithSummary("List widgets");""", true)]
    [InlineData("var route = builder.Route; builder.MapGet(route, Handler).WithName(builder.Name).WithSummary(builder.Summary);", true)]
    [InlineData("""builder.MapGet("/" + GetType().Name.ToLowerInvariant(), Handler);""", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).WithName(GetType().Name);""", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).WithSummary(GetType().Name);""", false)]
    [InlineData("""var route = GetType().Name; builder.MapGet(route, Handler);""", false)]
    [InlineData("builder.MapGet(ComputeRoute(), Handler);", false)]
    [InlineData("Register(builder);", false)]
    [InlineData("""builder.MapGet("/list", Handler).RequireAuthorization("read");""", true)]
    public async Task EndpointRenamePreservesMappedMetadata(string mapping, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("List", $$"""
            public void Map(EndpointMapBuilder builder) { {{mapping}} }
            private void Register(EndpointMapBuilder builder) => builder.MapGet(ComputeRoute(), Handler);
            private string ComputeRoute() => "/" + GetType().Name;
            private static NoContent Handler() => TypedResults.NoContent();
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PANHTTP006");

        var actions = await HttpWorkspace.ActionsAsync(endpoint, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldContain(mapping);
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Renaming a group preserves the prefix of its nested ASP.NET Core route group")]
    [InlineData("\"/area\"", true)]
    [InlineData("\"/\" + GetType().Name.ToLowerInvariant()", false)]
    public async Task GroupRenamePreservesMappedPrefix(string prefix, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        var endpoint = workspace.Add("Features/Widgets/WidgetGroup.cs", $$"""
            namespace Sample.Presentation.Features.Widgets;

            internal sealed class WidgetGroup : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints)
                {
                    var nested = endpoints.MapGroup({{prefix}});
                    EndpointMapper.MapGroupEndpoints<WidgetGroup>(nested, endpoints.ServiceProvider);
                }
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PANHTTP002");

        var actions = await HttpWorkspace.ActionsAsync(endpoint, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldContain($"endpoints.MapGroup({prefix})");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }
}
