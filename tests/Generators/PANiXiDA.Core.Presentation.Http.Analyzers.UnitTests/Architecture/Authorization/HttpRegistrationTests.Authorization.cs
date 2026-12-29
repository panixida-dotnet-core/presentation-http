using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Duplicate authorization highlights the method name, including explicit type arguments")]
    [InlineData("route.AllowAnonymous()", "AllowAnonymous")]
    [InlineData("AuthorizationEndpointConventionBuilderExtensions.AllowAnonymous<RouteHandlerBuilder>(route)", "AllowAnonymous<RouteHandlerBuilder>")]
    public async Task AuthorizationDiagnosticName(string call, string expectedSpan)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                {{call}};
                {{call}};
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP016");
        diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldBe(expectedSpan);
    }

    [Fact(DisplayName = "A runtime policy declares authorization without asserting a duplicate")]
    public async Task RuntimePolicyIsExplicit()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var policy = Environment.MachineName;
                builder.MapGet(builder.Route, TypedResults.NoContent).RequireAuthorization(policy).RequireAuthorization(policy);
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "An endpoint with no statically mapped group still needs an explicit authorization declaration")]
    public async Task AuthorizationWhenGroupHasNoMapping()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(mapping: string.Empty);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP015");
    }

    [Fact(DisplayName = "A group declaration differs from a separately declared endpoint policy")]
    public async Task InheritedDifferentPolicyIsNotDuplicate()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(mapping: string.Empty);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.Group.RequireAuthorization("Members");
                builder.MapGet(builder.Route, TypedResults.NoContent).RequireAuthorization("Admins");
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Authorization inherited from multiple mappings applies only when each mapping makes the same decision")]
    [InlineData("RequireAuthorization()", "", null)]
    [InlineData("RequireAuthorization()", ".RequireAuthorization()", "PHTTP016")]
    [InlineData("AllowAnonymous()", ".RequireAuthorization()", null)]
    [InlineData("", "", "PHTTP015")]
    [InlineData("", ".RequireAuthorization()", null)]
    public async Task MultipleMappingsAuthorizeIndependently(string secondDecision, string localDecision, string? expected)
    {
        using var workspace = new HttpWorkspace();
        var secondPolicy = secondDecision.Length == 0 ? string.Empty : "second." + secondDecision + ";";
        workspace.AddGroup($$"""
            var first = endpoints.MapGroup("/first").RequireAuthorization();
            var second = endpoints.MapGroup("/second");
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(first, endpoints.ServiceProvider);
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(second, endpoints.ServiceProvider);
            {{secondPolicy}}
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent){{localDecision}};
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(expected is null ? [] : [expected]);
    }

    [Fact(DisplayName = "Each route requires its own authorization or inherits the actual group decision")]
    public async Task AuthorizationIsScopedToBuilderAndRegistration()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("""
            var group = endpoints.MapGroup("/widgets");
            endpoints.MapGroup("/unrelated").RequireAuthorization();
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(group, endpoints.ServiceProvider);
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var anonymous = builder.ApplyMetadata(builder.MapGet(builder.Route, Get));
                anonymous.AllowAnonymous();
                anonymous.AllowAnonymous();
                EndpointRouteBuilderExtensions.MapPost(handler: Get, endpoints: builder, pattern: builder.Route);
            }
            private static NoContent Get() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP015", "PHTTP016"]);
    }

    [Fact(DisplayName = "Group metadata is associated with the custom route group passed to EndpointMapper")]
    public async Task CustomGroupOverload()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("""
            var group = endpoints.MapGroup("/widgets");
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(group, endpoints.ServiceProvider);
            group.RequireAuthorization("Members");
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Get).RequireAuthorization("Members");
                builder.MapPost(builder.Route, Get).AllowAnonymous();
                builder.MapPatch(builder.Route, Get).RequireAuthorization("Admin");
            }
            private static NoContent Get() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PHTTP016");
    }

    [Theory(DisplayName = "Endpoint registration inherits authorization from its parent route groups")]
    [InlineData("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(parent);")]
    [InlineData("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(parent.MapGroup(\"/widgets\"), endpoints.ServiceProvider);")]
    public async Task NestedGroupAuthorization(string registration)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup($$"""
            var root = endpoints.MapGroup("/api").RequireAuthorization();
            var parent = root.MapGroup("/version");
            {{registration}}
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, TypedResults.NoContent);
                builder.MapPost(builder.Route, TypedResults.NoContent).RequireAuthorization();
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP016");
    }

    [Theory(DisplayName = "Registrations mapped through the builder group retain authorization and pagination checks")]
    [InlineData("", "PHTTP015")]
    [InlineData("group.RequireAuthorization();", "PHTTP016")]
    public async Task RegistrationThroughBuilderGroup(string authorization, string expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var group = builder.Group;
                {{authorization}}
                builder.ApplyMetadata(group.MapGet(builder.Route, Handle)).Produces<PaginationResult<ItemResponse>>();
                builder.ApplyMetadata(builder.Group.MapPost(builder.Route, Handle)).RequireAuthorization();
            }
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe([expected, "PHTTP017"]);
    }

    [Theory(DisplayName = "Registrations through nested endpoint subgroups retain the originating builder")]
    [InlineData("", false, true)]
    [InlineData("parent.RequireAuthorization();", false, false)]
    [InlineData("parent.RequireAuthorization();", true, false)]
    [InlineData("if (Environment.TickCount > 0) { parent.RequireAuthorization(); }", true, true)]
    public async Task NestedEndpointRegistration(string authorization, bool nestedBlock, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        const string mapping = "leaf.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var parent = builder.MapGroup("/nested");
                var leaf = parent.MapGroup("/leaf");
                builder.MapGroup("/unrelated").RequireAuthorization();
                {{authorization}}
                {{(nestedBlock ? "{ " + mapping + " }" : mapping)}}
            }
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(Page());
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PHTTP015"] : []);
    }
}
