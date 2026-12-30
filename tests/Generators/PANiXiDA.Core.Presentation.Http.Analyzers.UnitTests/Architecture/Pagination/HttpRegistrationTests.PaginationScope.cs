using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Each generated route must declare the pagination returned by its handler")]
    [InlineData(false, "ListEndpoint.g.cs")]
    [InlineData(true, "ListEndpoint.g.cs")]
    [InlineData(true, "ListEndpoint.cs")]
    public async Task PaginationInGeneratedEndpoint(bool sourceGenerator, string file)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        workspace.AddGroup();
        const string source = """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "ListWidgets";
                public string Route => "/";
                public string Summary => "List widgets";

                public void Map(EndpointMapBuilder builder)
                {
                    builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();
                    builder.MapPost("/missing", Handle);
                }

                private static Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                    Task.FromResult<IResult>(TypedResults.Ok((PaginationResult<string>)null!));
            }
            """;
        if (!sourceGenerator)
        {
            workspace.Add("Generated/" + file, source);
        }

        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        if (sourceGenerator)
        {
            CSharpGeneratorDriver.Create(new AuthorizationGenerator(file, source).AsSourceGenerator())
                .RunGeneratorsAndUpdateCompilation(compilation, out compilation, out var generatorDiagnostics, HttpWorkspace.Token);
            generatorDiagnostics.ShouldBeEmpty();
        }

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP017");
        diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/missing");
    }

    [Fact(DisplayName = "Nested registrations are checked once for the real route builder and Produces call")]
    public async Task PaginationInNestedMappings()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Register();
                void Register()
                {
                    IEndpointRouteBuilder routes = builder;
                    Action callback = () =>
                    {
                        var route = routes.MapGet("/valid", Handle);
                        route.Produces<PaginationResult<string>>();
                        var invalid = routes.MapPost("/missing", Handle);
                        Other.Produces<PaginationResult<string>>(invalid);
                    };
                    callback();
                }
            }

            private static IResult Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                TypedResults.Ok((PaginationResult<string>)null!);

            private static class Other
            {
                internal static void Produces<T>(RouteHandlerBuilder route) { }
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP017");
        diagnostic.Location.SourceTree!.GetText(HttpWorkspace.Token).ToString(diagnostic.Location.SourceSpan).ShouldContain("/missing");
    }

    [Fact(DisplayName = "EndpointMapBuilder registrations are checked in mapping helpers outside the endpoint class")]
    public async Task PaginationInExternalMappingHelper()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) => Routes.Add(builder);");
        workspace.Add("Routes.cs", """
            internal static class Routes
            {
                internal static void Add(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);

                private static async Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting)
                {
                    await Task.CompletedTask;
                    return TypedResults.Ok((PaginationResult<string>)null!);
                }
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP017");
        diagnostic.Location.SourceTree!.FilePath.ShouldEndWith("Routes.cs");
    }

    [Theory(DisplayName = "Unbound pagination checks respect registration reachability at each known mapping call")]
    [InlineData("Register(builder, false);", false)]
    [InlineData("Register(builder, true);", true)]
    [InlineData("Register(builder, false); Register(builder, true);", true)]
    [InlineData("Register(builder, true); Register(builder, false);", true)]
    [InlineData("Register(builder, Environment.TickCount > 0);", true)]
    [InlineData("", true)]
    public async Task PaginationInBoundMappingBranches(string mapping, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{mapping}}
            }

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                if (enabled) builder.MapGet(builder.Route, Handle).AllowAnonymous();
            }

            private static IResult Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                TypedResults.Ok((PaginationResult<string>)null!);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "A registration skipped by one endpoint remains checked when another endpoint executes it")]
    [InlineData("false", "false", false)]
    [InlineData("false", "true", true)]
    [InlineData("true", "false", true)]
    [InlineData("true", "true", true)]
    public async Task PaginationInSharedBoundMappings(string first, string second, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $"public void Map(EndpointMapBuilder builder) => Routes.Register(builder, {first});");
        workspace.AddEndpoint("SearchEndpoint", $"public void Map(EndpointMapBuilder builder) => Routes.Register(builder, {second});", scenario: "Search");
        workspace.Add("Routes.cs", """
            internal static class Routes
            {
                internal static void Register(EndpointMapBuilder builder, bool enabled)
                {
                    if (enabled) builder.MapGet(builder.Route, Handle);
                }

                private static IResult Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                    TypedResults.Ok((PaginationResult<string>)null!);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "A known delegate factory is evaluated at its mapped handler")]
    [InlineData("TypedResults.Ok((PaginationResult<string>)null!)", false)]
    [InlineData("TypedResults.Ok(42)", true)]
    public async Task PaginationFromHandlerFactory(string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, CreateHandler())
                .Produces<PaginationResult<string>>();

            private static Func<PaginationParameters, SortingParameters, Task<IResult>> CreateHandler() => Handle;

            private static async Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting)
            {
                await Task.CompletedTask;
                return {{result}};
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }
}
