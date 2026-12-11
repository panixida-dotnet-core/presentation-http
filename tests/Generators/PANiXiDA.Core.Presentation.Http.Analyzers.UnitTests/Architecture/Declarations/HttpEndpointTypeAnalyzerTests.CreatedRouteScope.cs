using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Theory(DisplayName = "Calls in a partial endpoint file include in-file helper types and receive one diagnostic each")]
    [InlineData(SourceExtension, false, false)]
    [InlineData(GeneratedExtension, false, true)]
    [InlineData(SourceExtension, true, true)]
    public async Task CreatedRouteInPartialFile(string extension, bool useGenerator, bool generated)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) { }", modifiers: "internal sealed partial");
        workspace.Add("Other.cs", """
            internal static class UnmappedHelper
            {
                internal static IResult Make() => TypedResults.CreatedAtRoute();
            }
            """);
        var compilation = await CompileAsync(workspace, useGenerator, (WidgetsScenario + extension, $$"""
            namespace {{CreatedRouteNamespace}};

            internal sealed partial class ListEndpoint
            {
                private readonly IResult response = Results.CreatedAtRoute(routeName: "Initial");

                private sealed class Handler
                {
                    internal IResult Build()
                    {
                        IResult Create() => TypedResults.CreatedAtRoute(routeName: "Nested");
                        return Create();
                    }
                }
            }

            internal static class Sibling
            {
                internal static IResult Make() => Results.CreatedAtRoute(routeName: "Sibling");
            }
            """));

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.CreatedRoute
            && diagnostic.Properties.ContainsKey(HttpDiagnosticProperties.GeneratedDeclaration) == generated);
        diagnostics.Select(Identifier).Order().ShouldBe(["\"Initial\"", "\"Nested\"", "\"Sibling\""]);
    }

    [Theory(DisplayName = "An external handler registered by multiple endpoints reports the offending call once")]
    [InlineData(SourceExtension, false, false)]
    [InlineData(GeneratedExtension, false, true)]
    [InlineData(SourceExtension, true, true)]
    public async Task CreatedRouteInExternalHandler(string extension, bool useGenerator, bool generated)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Shared.Create);");
        workspace.AddEndpoint("SecondEndpoint", "public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Shared.Create);");
        var compilation = await CompileAsync(workspace, useGenerator, ("External" + extension, """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal static class Shared
            {
                internal static IResult Create() => Results.CreatedAtRoute(routeName: "Registered");
                internal static IResult Unmapped() => Results.CreatedAtRoute(routeName: "Other");
            }
            """));

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);
        var diagnostic = diagnostics.ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(HttpDiagnosticIds.CreatedRoute);
        Identifier(diagnostic).ShouldBe("\"Registered\"");
        diagnostic.Properties.ContainsKey(HttpDiagnosticProperties.GeneratedDeclaration).ShouldBe(generated);
    }

    [Fact(DisplayName = "An authored type shadowing the full ASP.NET factory name is not a framework factory")]
    public async Task CreatedRouteOnShadowFactory()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) { }

            internal IResult Create() => Microsoft.AspNetCore.Http.TypedResults.CreatedAtRoute(routeName: "Foreign");
            """);
        workspace.Add("Shadow.cs", """
            namespace Microsoft.AspNetCore.Http;

            internal static class TypedResults
            {
                internal static IResult CreatedAtRoute(string routeName) => Results.Ok(routeName);
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The typed name follows the endpoint contract through overrides and rejects explicitly hidden properties")]
    [InlineData("public override string Name => \"ListWidgets\";", true)]
    [InlineData("public new string Name => \"Other\";", false)]
    public async Task CreatedRouteContractProperty(string declaration, bool valid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, $$"""
            namespace {{CreatedRouteNamespace}};

            internal abstract class BaseEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public virtual string Name => "ListWidgets";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class ListEndpoint : BaseEndpoint
            {
                {{declaration}}
                internal IResult Create() => TypedResults.CreatedAtRoute(routeName: new ListEndpoint().Name);
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).Select(diagnostic => diagnostic.Id)
            .ShouldBe(valid ? [] : [HttpDiagnosticIds.CreatedRoute]);
    }
}
