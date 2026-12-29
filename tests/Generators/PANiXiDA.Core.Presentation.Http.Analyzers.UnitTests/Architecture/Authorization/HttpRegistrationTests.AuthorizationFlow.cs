using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Fact(DisplayName = "A conditional authorization declaration cannot cover an earlier route")]
    public async Task ConditionalAuthorization()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var handler = Handle;
                var get = builder.MapGet(builder.Route, handler);
                if (Environment.TickCount > 0)
                {
                    get.AllowAnonymous();
                }

                var post = builder.MapPost(builder.Route, handler);
                if (Environment.TickCount > 0)
                {
                    return;
                }

                post.AllowAnonymous();

                var put = builder.MapPut(builder.Route, handler);
                _ = Environment.TickCount > 0 ? put.AllowAnonymous() : put;

                var patch = builder.MapPatch(builder.Route, handler);
                _ = Environment.TickCount switch
                {
                    0 when patch.AllowAnonymous() is not null => true,
                    _ => false
                };
            }
            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(4);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PHTTP015");
    }

    [Theory(DisplayName = "Short-circuit and conditional-access authorization cannot cover an unconditional route")]
    [InlineData("route?.AllowAnonymous();")]
    [InlineData("_ = Environment.TickCount > 0 && route.AllowAnonymous() is not null;")]
    [InlineData("_ = Environment.TickCount > 0 || route.AllowAnonymous() is not null;")]
    [InlineData("_ = maybe ?? route.AllowAnonymous();")]
    public async Task ConditionalAuthorizationExpressions(string statement)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                RouteHandlerBuilder? maybe = null;
                {{statement}}
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP015");
    }

    [Fact(DisplayName = "A handler obtained at runtime still requires authorization on its registration")]
    public async Task AuthorizationWithRuntimeHandler()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", """
            private static RequestDelegate Handler => _ => Task.CompletedTask;
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handler);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP015", "PHTTP017"]);
    }

    [Theory(DisplayName = "Fallback RequestDelegate registrations require authorization intent")]
    [InlineData("builder.MapFallback((HttpContext context) => Task.CompletedTask);", true)]
    [InlineData("builder.MapFallback(builder.Route, (HttpContext context) => Task.CompletedTask);", true)]
    [InlineData("builder.MapFallback((HttpContext context) => Task.CompletedTask).AllowAnonymous();", false)]
    public async Task FallbackAuthorization(string registration, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) { {{registration}} }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PHTTP015"] : []);
    }

    [Theory(DisplayName = "Authorization and pagination metadata stay attached after adding an endpoint filter")]
    [InlineData(".AddEndpointFilter<PassThroughFilter>()")]
    [InlineData(".AddEndpointFilter((context, next) => next(context))")]
    [InlineData(".AddEndpointFilterFactory((_, next) => next)")]
    public async Task FilteredRouteConventions(string filter)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle)
                {{filter}}.RequireAuthorization().Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            private sealed class PassThroughFilter : IEndpointFilter
            {
                public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) => next(context);
            }
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Authorization intent is declared on the route registration or its group")]
    [InlineData("Authorize")]
    [InlineData("AllowAnonymous")]
    public async Task HandlerAttributesDoNotDeclareRegistrationIntent(string attribute)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            [Microsoft.AspNetCore.Authorization.{{attribute}}]
            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP015");
    }

    [Fact(DisplayName = "An endpoint group declaration applies to registrations through the same builder alias")]
    public async Task AuthorizationOnBuilderGroup()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var alias = builder;
                alias.Group.AllowAnonymous();
                alias.MapGet(alias.Route, TypedResults.NoContent).AllowAnonymous();
                builder.MapPost(builder.Route, TypedResults.NoContent);
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP016");
    }
}
