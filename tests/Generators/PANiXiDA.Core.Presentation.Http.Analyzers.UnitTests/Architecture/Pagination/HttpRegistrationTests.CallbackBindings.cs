using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Pagination resolves a single known linear delegate assignment")]
    [InlineData("handler = Handle;", false)]
    [InlineData("handler = RuntimeHandler;", true)]
    [InlineData("if (Environment.TickCount > 0) handler = Handle;", true)]
    [InlineData("handler = Handle; handler += Handle;", true)]
    [InlineData("handler = Handle; handler += Other; handler -= Other;", false)]
    public async Task PaginationForAssignedHandler(string assignment, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Func<NoContent> handler = null!;
                {{assignment}}
                builder.MapGet(builder.Route, handler).AllowAnonymous();
            }

            private static NoContent Handle() => TypedResults.NoContent();
            private static NoContent Other() => TypedResults.NoContent();
            private static extern Func<NoContent> RuntimeHandler { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Fact(DisplayName = "A known handler assignment outside an endpoint resolves after delegate removal")]
    public async Task PaginationForAssignedStandaloneHandler()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Registration.cs", """
            internal static class Registration
            {
                internal static void Map(EndpointMapBuilder builder)
                {
                    Func<NoContent> handler = Handle;
                    handler += Other;
                    handler -= Other;
                    builder.MapGet(builder.Route, handler).AllowAnonymous();
                }

                private static NoContent Handle() => TypedResults.NoContent();
                private static NoContent Other() => TypedResults.NoContent();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "A generic forwarding helper preserves the actual handler array element types")]
    [InlineData("Handle", false)]
    [InlineData("RuntimeHandler", true)]
    public async Task PaginationForGenericCallbackBindings(string handler, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                Forward(new Func<NoContent>[] { {{handler}} }, mapped => builder.MapGet(builder.Route, mapped).AllowAnonymous());

            private static void Forward<T>(T[] values, Action<T> action) => Array.ForEach(values, action);

            private static NoContent Handle() => TypedResults.NoContent();
            private static extern Func<NoContent> RuntimeHandler { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Pagination distinguishes opaque factories from factories that cannot return a handler")]
    [InlineData("private static extern Func<NoContent> GetHandler();", true)]
    [InlineData("private static Func<NoContent> GetHandler() => throw new InvalidOperationException();", false)]
    [InlineData("private static Func<NoContent> GetHandler() => Handle;", false)]
    public async Task PaginationForHandlerFactories(string factory, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, GetHandler()).AllowAnonymous();

            {{factory}}

            private static NoContent Handle() => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Pagination does not invent handler bindings for callbacks on a known empty array")]
    [InlineData("Array.ForEach(Array.Empty<Func<NoContent>>(), handler => builder.MapGet(builder.Route, handler).AllowAnonymous());", false)]
    [InlineData("Array.ForEach(Array.Empty<int>(), _ => Array.ForEach(RuntimeHandlers, handler => builder.MapGet(builder.Route, handler).AllowAnonymous()));", false)]
    [InlineData("Array.ForEach(RuntimeHandlers, handler => builder.MapGet(builder.Route, handler).AllowAnonymous());", true)]
    [InlineData("Array.ForEach(new Func<NoContent>[] { Handle }, handler => builder.MapGet(builder.Route, handler).AllowAnonymous());", false)]
    public async Task PaginationForEmptyCallbackInputs(string registration, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{registration}}
            }

            private static NoContent Handle() => TypedResults.NoContent();
            private static extern Func<NoContent>[] RuntimeHandlers { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }
}
