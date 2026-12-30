using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Metadata in a helper's final return applies if every route reaches it")]
    [InlineData("", false)]
    [InlineData("if (Environment.TickCount > 0) return route;", true)]
    [InlineData("return route;", true)]
    public async Task MetadataOnTerminalReturn(string earlyExit, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder);

            private static RouteHandlerBuilder Register(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, Handle);
                {{earlyExit}}
                return route.AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                Task.FromResult<IResult>(TypedResults.Ok((PaginationResult<string>)null!));
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order(StringComparer.Ordinal)
            .ShouldBe(missing ? [HttpDiagnosticIds.Authorization, HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Route metadata applies to each selected helper call and only those calls")]
    [InlineData("UseFirst ? Register(builder, \"/first\") : Register(builder, \"/second\")", "", false)]
    [InlineData("UseFirst ? Register(builder, \"/first\") : Register(builder, \"/second\")", "Register(builder, \"/unrelated\");", true)]
    [InlineData("UseFirst switch { true => Register(builder, \"/first\"), _ => Register(builder, \"/second\") }", "", false)]
    [InlineData("UseFirst switch { true => Register(builder, \"/first\"), _ => Register(builder, \"/second\") }", "Register(builder, \"/unrelated\");", true)]
    public async Task MetadataOnSelectedHelperRoute(string selection, string otherRoute, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = {{selection}};
                route.AllowAnonymous().Produces<PaginationResult<string>>();
                {{otherRoute}}
            }

            private static bool UseFirst => Environment.TickCount > 0;
            private static RouteHandlerBuilder Register(EndpointMapBuilder builder, string route) => builder.MapGet(route, Handle);
            private static Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                Task.FromResult<IResult>(TypedResults.Ok((PaginationResult<string>)null!));
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order(StringComparer.Ordinal)
            .ShouldBe(missing ? [HttpDiagnosticIds.Authorization, HttpDiagnosticIds.Pagination] : []);
    }
}
