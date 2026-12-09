using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Authorization on a builder group follows the same captured builder")]
    [InlineData("var path = Forward(builder);", "path", false)]
    [InlineData("var path = Forward(builder);", "path", true)]
    [InlineData("EndpointMapBuilder path = builder;", "path", true)]
    [InlineData("", "builder", true)]
    public async Task AuthorizationUsesStableBuilder(string declaration, string variable, bool reassign)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        var assignment = reassign ? $"{variable} = GetOtherBuilder();" : string.Empty;
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{declaration}}
                {{variable}}.Group.RequireAuthorization();
                {{assignment}}
                {{variable}}.MapGet({{variable}}.Route, TypedResults.NoContent).RequireAuthorization();
            }
            private static EndpointMapBuilder Forward(EndpointMapBuilder builder) => builder;
            private static EndpointMapBuilder GetOtherBuilder() => throw new NotImplementedException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(reassign ? [] : ["PANHTTP016"]);
    }

    [Fact(DisplayName = "Different builder parameters do not share their group authorization")]
    public async Task DistinctBuilderParameters()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Bind(builder, builder);
                static void Bind(EndpointMapBuilder read, EndpointMapBuilder write)
                {
                    write.Group.AllowAnonymous();
                    read.MapGet(read.Route, TypedResults.NoContent);
                }
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe("PANHTTP015");
    }

    [Theory(DisplayName = "An unrelated group property does not declare authorization on the endpoint builder")]
    [InlineData("Group")]
    [InlineData("Routes")]
    public async Task ForeignGroupProperty(string property)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var context = new Context(builder.Group);
                context.{{property}}.AllowAnonymous();
                context.{{property}}.MapGet("/external", TypedResults.NoContent);
                builder.MapGet(builder.Route, TypedResults.NoContent);
            }
            private sealed record Context(RouteGroupBuilder {{property}});
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe("PANHTTP015");
    }

    [Theory(DisplayName = "Group authorization must apply to every way the endpoint group is registered")]
    [InlineData("if (Environment.TickCount > 0) { group.RequireAuthorization(); }", true)]
    [InlineData("group.RequireAuthorization();", false)]
    public async Task ConditionalPolicyOnGroup(string metadata, bool required)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup($$"""
            var group = endpoints.MapGroup("/widgets");
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(group, endpoints.ServiceProvider);
            {{metadata}}
            """);
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);");

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(required ? ["PANHTTP015"] : []);
    }
}
