using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    private const string TypedRoute = "new ListEndpoint().Name";
    private const string WrongRoute = "new AnotherEndpoint().Name";
    private const string StringRoute = "\"ListWidgets\"";
    private const string FrameworkCall = "TypedResults.CreatedAtRoute()";
    private const string CreatedRouteNamespace = "Sample.Presentation.Features.Widgets.Read.List";

    public static TheoryData<string, string?> RouteCalls => new()
    {
        { $"Results.CreatedAtRoute(routeName: {TypedRoute}, routeValues: new {{ id = 1 }})", null },
        { $"TypedResults.CreatedAtRoute(routeValues: new {{ id = 1 }}, routeName: {TypedRoute})", null },
        { $"TypedResults.CreatedAtRoute(value: 1, routeName: {TypedRoute}, routeValues: null)", null },
        { $"Results.CreatedAtRoute({TypedRoute}, null, 1)", TypedRoute },
        { $"TypedResults.CreatedAtRoute(1, {TypedRoute})", TypedRoute },
        { $"TypedResults.CreatedAtRoute(routeValues: null, routeName: {StringRoute})", StringRoute },
        { $"Results.CreatedAtRoute(routeName: {WrongRoute})", WrongRoute },
        { "Results.CreatedAtRoute(routeName: RouteName)", "RouteName" },
        { FrameworkCall, FrameworkCall },
        { $"CreatedAtRoute(routeName: {TypedRoute})", null },
        { "ForeignFactory.CreatedAtRoute(routeName: \"Other\")", null }
    };

    [Theory(DisplayName = "Authored CreatedAtRoute calls require an explicit routeName parameter and an endpoint contract property")]
    [MemberData(nameof(RouteCalls))]
    public Task AuthoredCreatedRoute(string call, string? violation) =>
        AssertCreatedRouteAsync(SourceExtension, false, call, violation);

    [Theory(DisplayName = "Physical generated files enforce the named CreatedAtRoute convention")]
    [MemberData(nameof(RouteCalls))]
    public Task CreatedRouteInGeneratedFile(string call, string? violation) =>
        AssertCreatedRouteAsync(GeneratedExtension, false, call, violation);

    [Theory(DisplayName = "Incremental generator output enforces the named CreatedAtRoute convention")]
    [MemberData(nameof(RouteCalls))]
    public Task CreatedRouteInIncrementalOutput(string call, string? violation) =>
        AssertCreatedRouteAsync(SourceExtension, true, call, violation);

    private static async Task AssertCreatedRouteAsync(string extension, bool useGenerator, string call, string? violation)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var compilation = await CompileAsync(workspace, useGenerator, (WidgetsScenario + extension, $$"""
            using static Microsoft.AspNetCore.Http.TypedResults;

            namespace {{CreatedRouteNamespace}};

            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "ListWidgets";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }

                private static string RouteName => new ListEndpoint().Name;

                private static IResult Response
                {
                    get
                    {
                        IResult Build() => {{call}};
                        return Build();
                    }
                }
            }

            internal sealed class AnotherEndpoint
            {
                internal string Name => "ListWidgets";
            }

            internal static class ForeignFactory
            {
                internal static IResult CreatedAtRoute(string routeName) => Results.Ok(routeName);
            }
            """));
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        if (violation is null)
        {
            diagnostics.ShouldBeEmpty();
            return;
        }

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(HttpDiagnosticIds.CreatedRoute);
        Identifier(diagnostic).ShouldBe(violation);
        diagnostic.Properties.ContainsKey(HttpDiagnosticProperties.GeneratedDeclaration)
            .ShouldBe(useGenerator || extension == GeneratedExtension);
    }
}
