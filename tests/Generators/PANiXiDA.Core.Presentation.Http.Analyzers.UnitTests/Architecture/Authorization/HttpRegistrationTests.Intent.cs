using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string IntentGroupMapping = "EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);";

    [Theory(DisplayName = "Authorization follows the actual registration through mapping helpers")]
    [InlineData("builder", "", true)]
    [InlineData("builder", ".AllowAnonymous()", false)]
    [InlineData("builder.Group.MapGroup(\"/nested\").RequireAuthorization()", "", false)]
    [InlineData("builder.Group.MapGroup(\"/nested\")", "", true)]
    public async Task HelperRegistration(string receiver, string decision, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => MapRoute({{receiver}});

            private static void MapRoute(IEndpointRouteBuilder routes)
            {
                routes.MapGet("/list", Handle){{decision}};
            }

            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Authorization follows explicitly invoked local route delegates")]
    [InlineData("register(builder);", "", true)]
    [InlineData("register(builder);", ".AllowAnonymous()", false)]
    [InlineData("register?.Invoke(builder);", "", true)]
    [InlineData("register?.Invoke(builder);", ".AllowAnonymous()", false)]
    [InlineData("Observe(); register(builder);", ".AllowAnonymous()", false)]
    [InlineData("_ = register;", "", false)]
    public async Task InvokedLocalRouteDelegate(string call, string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action<IEndpointRouteBuilder> register = routes => routes.MapGet("/list", TypedResults.NoContent){{authorization}};
                {{call}}
            }

            private static Action Observe => () => { };
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "An invoked delegate can apply policy to a captured route")]
    [InlineData("() => route.RequireAuthorization()", false)]
    [InlineData("() => { route.RequireAuthorization(); }", false)]
    [InlineData("() => { if (Environment.TickCount > 0) route.RequireAuthorization(); }", true)]
    [InlineData("ApplyPolicy", false)]
    public async Task InvokedRoutePolicy(string body, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Action apply = {{body}};
                apply.Invoke();

                void ApplyPolicy() => route.RequireAuthorization();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Each call of a group helper is checked with its own actual group")]
    [InlineData(".RequireAuthorization()", false)]
    [InlineData("", true)]
    public async Task GroupHelperMappings(string secondPolicy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup($$"""
            var first = endpoints.MapGroup("/first").RequireAuthorization();
            var second = endpoints.MapGroup("/second"){{secondPolicy}};
            MapInto(first);
            MapInto(second);

            static void MapInto(RouteGroupBuilder routes) =>
                EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(routes.MapGroup("/widgets"), ((IEndpointRouteBuilder)routes).ServiceProvider);
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Authorization intent is enforced on authored and generated endpoints")]
    [InlineData("Features/Widgets/Read/List/ListEndpoint.cs", false, false)]
    [InlineData("Generated/ListEndpoint.g.cs", false, true)]
    [InlineData("Generated/ListEndpoint.g.cs", false, false)]
    [InlineData("ListEndpoint.cs", true, true)]
    [InlineData("ListEndpoint.cs", true, false)]
    [InlineData("ListEndpoint.g.cs", true, false)]
    public async Task GeneratedAuthorization(string path, bool generator, bool authorized)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        workspace.AddGroup(IntentGroupMapping);
        var decision = authorized ? ".AllowAnonymous()" : string.Empty;
        var source = $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "ListWidgets";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent){{decision}};
            }
            """;
        if (!generator)
        {
            workspace.Add(path, source);
        }

        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        if (generator)
        {
            CSharpGeneratorDriver.Create(new AuthorizationGenerator(path, source).AsSourceGenerator())
                .RunGeneratorsAndUpdateCompilation(compilation, out compilation, out var diagnostics, HttpWorkspace.Token);
            diagnostics.ShouldBeEmpty();
        }

        var result = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        result.Select(diagnostic => diagnostic.Id).ShouldBe(authorized ? [] : [HttpDiagnosticIds.Authorization]);
    }

    private sealed class AuthorizationGenerator(string path, string source) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterPostInitializationOutput(output => output.AddSource(path, source));
    }

    [Fact(DisplayName = "Incomplete endpoint and group implementations cannot supply authorization intent")]
    public async Task MissingMapContracts()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/WidgetsEndpoints.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal sealed class WidgetsEndpoints : IEndpointGroup
            {
                public string Name => "Widgets";
                public string Route => "/widgets";
                public ApiVersion ApiVersion => new(1, 0);
            }
            """);
        workspace.AddEndpoint("MissingEndpoint", string.Empty);
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);");

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0535", "CS0535");

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }
}
