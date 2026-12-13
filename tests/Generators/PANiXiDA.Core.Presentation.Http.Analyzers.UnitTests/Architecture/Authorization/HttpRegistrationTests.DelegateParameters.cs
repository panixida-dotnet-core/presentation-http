using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Authorization follows a delegate passed to and invoked by a mapping helper")]
    [InlineData(true, "", true)]
    [InlineData(true, ".AllowAnonymous()", false)]
    [InlineData(false, "", true)]
    [InlineData(false, ".AllowAnonymous()", false)]
    public async Task PassedMappingDelegate(bool local, string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        var declaration = "static void Register(Action action) => action();";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Register(() => builder.MapGet(builder.Route, TypedResults.NoContent){{authorization}});
                {{(local ? declaration : string.Empty)}}
            }

            {{(local ? string.Empty : declaration)}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "Caller metadata applies to routes returned by forwarded delegate parameters")]
    public async Task MetadataOnForwardedDelegateResult()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Register(() => builder.MapGet(builder.Route, Handle))
                    .AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static RouteHandlerBuilder Register(Func<RouteHandlerBuilder> create) => Invoke(create);
            private static RouteHandlerBuilder Invoke(Func<RouteHandlerBuilder> create) => create();
            private static IResult Handle(PaginationParameters paging) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Recursive delegate expansion terminates and checks the known registration once")]
    public async Task RecursiveMappingDelegate()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            private delegate void Recur(Recur self, int depth);

            public void Map(EndpointMapBuilder builder)
            {
                Recur run = (self, depth) =>
                {
                    if (depth > 0) self(self, depth - 1);
                    builder.MapGet(builder.Route, TypedResults.NoContent);
                };
                run(run, 1);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }

    [Theory(DisplayName = "An outer arrow body cannot establish that a lambda always applies authorization")]
    [InlineData("if (Environment.TickCount > 0)", true)]
    [InlineData("", false)]
    public async Task AuthorizationInNestedBlockLambda(string condition, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Protect();

                void Protect() => Invoke(() => { {{condition}} route.RequireAuthorization(); });
            }

            private static void Invoke(Action action) => action();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A factory-returned mapping delegate retains the route builder it captured")]
    [InlineData("Create(builder)", "builder.Group.RequireAuthorization();", false)]
    [InlineData("Create(builder)", "", true)]
    [InlineData("Wrap(Wrap(Create(builder)))", "builder.Group.RequireAuthorization();", false)]
    public async Task AuthorizationFromFactoryReturnedDelegate(string factory, string policy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{policy}}
                var register = {{factory}};
                register();
            }

            private static Action Create(EndpointMapBuilder routes) =>
                () => routes.MapGet(routes.Route, TypedResults.NoContent);

            private static Action Wrap(Action next) => () => next();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "Recursive delegate factories terminate even when the lexical scope changes at each call")]
    public async Task RecursiveMappingDelegateFactory()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var register = Create(builder, 1);
                register();
            }

            private static Action Create(EndpointMapBuilder builder, int depth) =>
                () =>
                {
                    builder.MapGet(builder.Route, TypedResults.NoContent);
                    if (depth > 0)
                    {
                        var next = Create(builder, depth - 1);
                        next();
                    }
                };
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }
}
