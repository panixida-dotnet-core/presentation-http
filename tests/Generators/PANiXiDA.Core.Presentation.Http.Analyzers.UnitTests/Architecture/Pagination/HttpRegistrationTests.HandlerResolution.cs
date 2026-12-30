using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Pagination requires a resolvable handler on every feasible delegate branch")]
    [InlineData("RuntimeHandler", true)]
    [InlineData("choose ? (Func<NoContent>)Handle : RuntimeHandler", true)]
    [InlineData("choose switch { true => (Func<NoContent>)Handle, _ => RuntimeHandler }", true)]
    [InlineData("true ? (Func<NoContent>)Handle : RuntimeHandler", false)]
    [InlineData("choose ? (Func<NoContent>)Handle : throw new InvalidOperationException()", false)]
    [InlineData("(Func<NoContent>)Handle", false)]
    [InlineData("() => TypedResults.NoContent()", false)]
    public async Task PaginationRequiresResolvedHandler(string handler, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var choose = Environment.TickCount > 0;
                builder.MapGet(handler: {{handler}}, pattern: builder.Route);
            }

            private static Delegate RuntimeHandler => (Func<NoContent>)Handle;
            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
        if (unresolved)
        {
            diagnostics[0].GetMessage().ShouldContain("Resolve the handler");
        }
    }

    [Theory(DisplayName = "An unresolved handler is reported in physical generated files and incremental generator output")]
    [InlineData("Generated/ListEndpoint.g.cs", false, false)]
    [InlineData("Generated/ListEndpoint.g.cs", false, true)]
    [InlineData("ListEndpoint.cs", true, false)]
    [InlineData("ListEndpoint.cs", true, true)]
    public async Task GeneratedPaginationHandlerResolution(string path, bool generator, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var handler = unresolved ? "RuntimeHandler" : "Handle";
        var source = $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "ListWidgets";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) =>
                    Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, {{handler}}));

                private static Delegate RuntimeHandler => (Func<NoContent>)Handle;
                private static NoContent Handle() => TypedResults.NoContent();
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
                .RunGeneratorsAndUpdateCompilation(compilation, out compilation, out var generatorDiagnostics, HttpWorkspace.Token);
            generatorDiagnostics.ShouldBeEmpty();
        }

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Fact(DisplayName = "A reference conversion preserves a resolvable handler outside an endpoint")]
    public async Task PaginationResolvesConvertedHandler()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Registration.cs", """
            internal static class Registration
            {
                internal static void Map(EndpointMapBuilder builder) =>
                    builder.MapGet(builder.Route, (Delegate)(object)(Func<NoContent>)Handle);

                private static NoContent Handle() => TypedResults.NoContent();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Pagination binds helper arguments inside source callbacks")]
    [InlineData("ReadPage", false)]
    [InlineData("RuntimeHandler", true)]
    public async Task PaginationResolvesCallbackHelperArguments(string handler, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                Array.ForEach(new[] { 0 }, _ => Register(builder, {{handler}}));

            private static void Register(EndpointMapBuilder builder, Func<PaginationParameters, SortingParameters, IResult> handler) =>
                builder.MapGet(builder.Route, handler).Produces<PaginationResult<string>>();

            private static IResult ReadPage(PaginationParameters parameters, SortingParameters sorting) =>
                TypedResults.Ok((PaginationResult<string>)null!);

            private static extern Func<PaginationParameters, SortingParameters, IResult> RuntimeHandler { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Pagination resolves helper arguments captured by a local function used as an external callback")]
    [InlineData("ReadPage", false)]
    [InlineData("RuntimeHandler", true)]
    public async Task PaginationResolvesLocalCallbackHelperArguments(string handler, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{handler}});

            private static void Register(EndpointMapBuilder builder, Func<PaginationParameters, SortingParameters, IResult> handler)
            {
                Array.ForEach(new[] { 0 }, RegisterRoute);

                void RegisterRoute(int ignored) =>
                    builder.MapGet(builder.Route, handler).Produces<PaginationResult<string>>();
            }

            private static IResult ReadPage(PaginationParameters parameters, SortingParameters sorting) =>
                TypedResults.Ok((PaginationResult<string>)null!);

            private static extern Func<PaginationParameters, SortingParameters, IResult> RuntimeHandler { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "A nested callback checks the handler in every enclosing local function context")]
    [InlineData("Array.ForEach(new[] { RuntimeHandler }, Register);", true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => Register(Handle));", false)]
    public async Task PaginationChecksNestedCallbackContexts(string callback, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Register(Handle);
                {{callback}}

                void Register(Func<NoContent> handler) => Array.ForEach(new[] { 0 },
                    _ => builder.MapGet(builder.Route, handler).AllowAnonymous());
            }

            private static Func<NoContent> RuntimeHandler => Handle;
            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
        if (unresolved)
        {
            diagnostics[0].GetMessage().ShouldContain("Resolve the handler");
        }
    }
}
