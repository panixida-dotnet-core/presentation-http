using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Source registrations in external callbacks require a decision on their route or group")]
    [InlineData("Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", false, true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle).AllowAnonymous());", false, false)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", true, false)]
    [InlineData("Array.ForEach(new[] { builder }, routes => routes.MapGet(routes.Route, Handle).RequireAuthorization());", false, false)]
    [InlineData("Array.ForEach(new[] { builder }, routes => routes.MapGet(routes.Route, Handle));", false, true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { var route = builder.MapGet(builder.Route, Handle); route.RequireAuthorization(); });", false, false)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { builder.Group.AllowAnonymous(); builder.MapGet(builder.Route, Handle); });", false, false)]
    [InlineData("builder.Group.RequireAuthorization(); Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", false, false)]
    [InlineData("if (Environment.TickCount > 0) builder.Group.RequireAuthorization(); Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", false, true)]
    [InlineData("Protect(builder); Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", false, false)]
    [InlineData("ForwardPolicy(builder); Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", false, false)]
    [InlineData("if (Environment.TickCount > 0) Protect(builder); Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", false, true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle)); Protect(builder);", false, true)]
    [InlineData("Protect(Other); Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, Handle));", false, true)]
    [InlineData("builder.Group.RequireAuthorization(); Array.ForEach(new[] { 0 }, Register); void Register(int ignored) => builder.MapGet(builder.Route, Handle);", false, false)]
    [InlineData("void Register(int ignored) => builder.MapGet(builder.Route, Handle); Protect(builder); Array.ForEach(new[] { 0 }, Register);", false, false)]
    [InlineData("Array.ForEach(new[] { 0 }, Register); Protect(builder); Array.ForEach(new[] { 1 }, Register); void Register(int ignored) => builder.MapGet(builder.Route, Handle);", false, true)]
    [InlineData("Protect(Other); Array.ForEach(new[] { 0 }, Register); void Register(int ignored) => builder.MapGet(builder.Route, Handle);", false, true)]
    [InlineData("Protect(builder); Array.ForEach(new[] { 0 }, index => Register(index)); void Register(int ignored) => builder.MapGet(builder.Route, Handle);", false, false)]
    [InlineData("Protect(builder); Array.ForEach(new[] { 0 }, _ => Array.ForEach(new[] { 0 }, Register)); void Register(int ignored) => builder.MapGet(builder.Route, Handle);", false, false)]
    [InlineData("Array.ForEach(new[] { 0 }, Ignore); Protect(builder); Array.ForEach(new[] { 0 }, Register); void Register(int ignored) => builder.MapGet(builder.Route, Handle); static void Ignore(int ignored) { }", false, false)]
    [InlineData("Protect(builder); void Register() => builder.MapGet(builder.Route, Handle);", false, true)]
    [InlineData("Protect(builder); Array.ForEach(new[] { 0 }, _ => Array.ForEach(new[] { 0 }, ignored => builder.MapGet(builder.Route, Handle)));", false, false)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => Apply(builder.MapGet(builder.Route, Handle)));", false, false)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { var route = builder.MapGet(builder.Route, Handle); if (Environment.TickCount > 0) route.RequireAuthorization(); });", false, true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { builder.MapGet(builder.Route, Handle); builder.MapGet(\"/other\", Handle).RequireAuthorization(); });", false, true)]
    [InlineData("Array.ForEach(new[] { 0 }, _ => { Array.ForEach(new[] { 0 }, ignored => builder.MapGet(builder.Route, Handle)); });", true, false)]
    [InlineData("Action register = () => builder.MapGet(builder.Route, Handle); register();", false, true)]
    [InlineData("void Register() => builder.MapGet(builder.Route, Handle); _ = (Action)Register;", false, true)]
    public async Task SourceCallbackAuthorization(string statements, bool groupIntent, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(groupIntent ? IntentGroupMapping.TrimEnd(';') + ".RequireAuthorization();" : IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{statements}}
            }

            private static NoContent Handle() => TypedResults.NoContent();
            private static void Apply(RouteHandlerBuilder route) => route.AllowAnonymous();
            private static void Protect(EndpointMapBuilder routes) => routes.Group.RequireAuthorization();
            private static void ForwardPolicy(EndpointMapBuilder routes) => Protect(routes);
            private static extern EndpointMapBuilder Other { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "Source callbacks in partial and generated endpoints receive the same authorization diagnostic")]
    [InlineData("Features/Widgets/Read/List/Callbacks.cs", false)]
    [InlineData("Generated/Callbacks.g.cs", false)]
    [InlineData("Callbacks.cs", true)]
    public async Task GeneratedSourceCallbackAuthorization(string path, bool generator)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed partial class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "ListWidgets";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) => Register(builder);
            }
            """);
        const string Source = """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed partial class ListEndpoint
            {
                private static void Register(EndpointMapBuilder builder) =>
                    Array.ForEach(new[] { 0 }, _ => builder.MapGet(builder.Route, TypedResults.NoContent));
            }
            """;
        if (!generator)
        {
            workspace.Add(path, Source);
        }

        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        if (generator)
        {
            CSharpGeneratorDriver.Create(new AuthorizationGenerator(path, Source).AsSourceGenerator())
                .RunGeneratorsAndUpdateCompilation(compilation, out compilation, out var generatorDiagnostics, HttpWorkspace.Token);
            generatorDiagnostics.ShouldBeEmpty();
        }

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(HttpDiagnosticIds.Authorization);
        diagnostic.Location.SourceTree!.FilePath.ShouldEndWith(path);
    }

    [Theory(DisplayName = "Route calls in endpoint initializers are checked without attributing lookalike methods to ASP.NET Core")]
    [InlineData("other.MapGet(\"/list\", TypedResults.NoContent)", true)]
    [InlineData("other.MapGet(\"/list\", TypedResults.NoContent).RequireAuthorization()", false)]
    [InlineData("new OtherRoutes().MapGet(\"/list\", TypedResults.NoContent)", false)]
    public async Task SourceRegistrationInInitializer(string registration, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            private static EndpointMapBuilder other = null!;
            private static RouteHandlerBuilder route = {{registration}};

            public void Map(EndpointMapBuilder builder) { }

            private sealed class OtherRoutes
            {
                public RouteHandlerBuilder MapGet(string pattern, Func<NoContent> handler) => throw new NotSupportedException();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "A source EndpointMapBuilder registration remains in scope when a helper invocation cannot reach it")]
    public async Task SourceRegistrationInSkippedHelper()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => Register(builder, false);

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                if (enabled) builder.MapGet(builder.Route, TypedResults.NoContent);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }
}
