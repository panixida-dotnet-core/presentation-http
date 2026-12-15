using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Renaming an endpoint preserves route metadata and authorization specified in its registrations")]
    [InlineData("""builder.MapGet("/list", Handler).WithName("List").WithSummary("List widgets");""", true)]
    [InlineData("var route = builder.Route; builder.MapGet(route, Handler).WithName(builder.Name).WithSummary(builder.Summary);", true)]
    [InlineData("""builder.MapGet("/" + GetType().Name.ToLowerInvariant(), Handler);""", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).WithName(GetType().Name);""", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).WithSummary(GetType().Name);""", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithMetadata(new EndpointNameMetadata(GetType().Name));", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithMetadata(new RouteNameMetadata(GetType().Name));", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithMetadata(new EndpointNameMetadata(builder.Name));", true)]
    [InlineData("""builder.MapGet(builder.Route, Handler).WithMetadata([new EndpointNameMetadata("List"), "marker"]);""", true)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithMetadata(new object());", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithMetadata(CurrentMetadata());", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithMetadata(BuildMetadata());", false)]
    [InlineData("""object[] items = [new EndpointNameMetadata("List")]; items[0] = new EndpointNameMetadata(GetType().Name); builder.MapGet(builder.Route, Handler).WithMetadata(items);""", false)]
    [InlineData("""var route = GetType().Name; builder.MapGet(route, Handler);""", false)]
    [InlineData("builder.MapGet(ComputeRoute(), Handler);", false)]
    [InlineData("Register(builder);", false)]
    [InlineData("builder.RegisterOpaque();", false)]
    [InlineData("RegisterValue(Environment.TickCount); builder.MapFallback(Handler);", true)]
    [InlineData("builder.MapGet(OtherBuilder.Route, Handler);", false)]
    [InlineData("var route = builder.Route; if (Environment.TickCount > 0) route = builder.Name; builder.MapGet(route, Handler);", false)]
    [InlineData("""builder.MapGet("/list", Handler).RequireAuthorization("read");""", true)]
    [InlineData("builder.MapGet(builder.Route, Handler).RequireAuthorization(Policy);", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).RequireAuthorization(GetType().Name);", false)]
    [InlineData("var policy = GetType().Name; builder.MapGet(builder.Route, Handler).RequireAuthorization(policy);", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Policy = GetType().Name });", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Policy = "read" });""", true)]
    [InlineData("builder.MapGet(builder.Route, Handler).RequireRateLimiting(GetType().Name);", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).RequireRateLimiting("read");""", true)]
    [InlineData("builder.MapGet(builder.Route, Handler).RequireCors(GetType().Name);", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).RequireCors("read");""", true)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithRequestTimeout(GetType().Name);", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithDisplayName(GetType().Name);", false)]
    [InlineData("builder.MapGet(builder.Route, Handler).WithTags(GetType().Name);", false)]
    [InlineData("""builder.MapGet(builder.Route, Handler).WithTags("Widgets", "List");""", true)]
    [InlineData("""builder.MapGet(builder.Route, Handler).WithTags(["Widgets", "List"]);""", true)]
    [InlineData("""string[] tags = ["Widgets"]; tags[0] = GetType().Name; builder.MapGet(builder.Route, Handler).WithTags(tags);""", false)]
    public async Task EndpointRenamePreservesMappedMetadata(string mapping, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("List", $$"""
            public void Map(EndpointMapBuilder builder) { {{mapping}} }
            private static readonly string Policy = Environment.MachineName;
            private void Register(EndpointMapBuilder builder) => builder.MapGet(ComputeRoute(), Handler);
            private static void RegisterValue(int value) { }
            private static EndpointMapBuilder OtherBuilder => throw new NotSupportedException();
            private static object[] BuildMetadata() => throw new NotSupportedException();
            private object CurrentMetadata() => new EndpointNameMetadata(GetType().Name);
            private string ComputeRoute() => "/" + GetType().Name;
            private static NoContent Handler() => TypedResults.NoContent();
            """);
        workspace.Add("EndpointExtensions.cs", """
            internal static class EndpointExtensions
            {
                internal static void RegisterOpaque(this EndpointMapBuilder builder) { }
            }
            """);
        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);
        var diagnostic = diagnostics.Where(diagnostic => diagnostic.Id == "PHTTP006").ShouldHaveSingleItem();
        diagnostics.Where(other => other != diagnostic).ShouldAllBe(other => other.Id == "PHTTP015");

        var actions = await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldContain(mapping);
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldHaveSingleItem().Id.ShouldBe("PHTTP015");
    }

    [Theory(DisplayName = "Renaming a group preserves the prefix of its nested ASP.NET Core route group")]
    [InlineData("\"/area\"", true)]
    [InlineData("\"/\" + GetType().Name.ToLowerInvariant()", false)]
    public async Task GroupRenamePreservesMappedPrefix(string prefix, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        var endpoint = workspace.Add("Features/Widgets/WidgetGroup.cs", $$"""
            namespace Sample.Presentation.Features.Widgets;

            internal sealed class WidgetGroup : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints)
                {
                    var nested = endpoints.MapGroup({{prefix}});
                    EndpointMapper.MapGroupEndpoints<WidgetGroup>(nested, endpoints.ServiceProvider);
                }
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PHTTP002");

        var actions = await HttpWorkspace.ActionsAsync(endpoint, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldContain($"endpoints.MapGroup({prefix})");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "An endpoint group rename requires a mapped implementation with available source")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GroupRenameRequiresMappedSource(bool externalMap)
    {
        using var workspace = new HttpWorkspace();
        var interfaces = externalMap ? "ExternalMap, IEndpointGroup" : "IEndpointGroup";
        var modifier = externalMap ? "new" : string.Empty;
        var source = workspace.Add("Features/Widgets/WidgetGroup.cs", $$"""
            namespace Sample.Presentation.Features.Widgets;
            internal sealed class WidgetGroup : {{interfaces}}
            {
                public {{modifier}} string Route => "/widgets";
                public {{modifier}} string Name => "Widgets";
                public {{modifier}} ApiVersion ApiVersion => new(1, 0);
            }
            """);
        if (externalMap)
        {
            var library = CSharpCompilation.Create("ExternalMaps", [CSharpSyntaxTree.ParseText("""
                using Asp.Versioning;
                using Microsoft.AspNetCore.Routing;
                using PANiXiDA.Core.Presentation.Http.Endpoints;
                public abstract class ExternalMap : IEndpointGroup
                {
                    public string Route => "/legacy";
                    public string Name => "Legacy";
                    public ApiVersion ApiVersion => new(1, 0);
                    public void Map(IEndpointRouteBuilder endpoints) { }
                }
                """, cancellationToken: HttpWorkspace.Token)], source.Project.MetadataReferences,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = library.Emit(image, cancellationToken: HttpWorkspace.Token);
            emitted.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
            source = source.Project.AddMetadataReference(MetadataReference.CreateFromImage(image.ToArray())).GetDocument(source.Id)!;
        }

        var properties = System.Collections.Immutable.ImmutableDictionary<string, string?>.Empty.Add("Target", "WidgetsEndpoints");
        var diagnostic = await DiagnosticOnAsync(source, "PHTTP002", "WidgetGroup", properties);

        (await HttpWorkspace.ActionsAsync(source, diagnostic)).ShouldBeEmpty();
    }
}
