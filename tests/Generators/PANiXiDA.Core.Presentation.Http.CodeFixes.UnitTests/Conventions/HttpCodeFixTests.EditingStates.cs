using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers;
using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    private const string EndpointClass = "ListEndpoint";
    private const string EndpointLayoutDiagnostic = "PANHTTP005";
    private const string EndpointSuffixDiagnostic = "PANHTTP006";
    private const string RouteNameDiagnostic = "PANHTTP012";
    private const string MapperDiagnostic = "PANHTTP013";
    private const string RedundantAuthorizationDiagnostic = "PANHTTP016";

    [Theory(DisplayName = "The route fixer declines stale locations and expressions that have no constant route name")]
    [InlineData("return TypedResults.NoContent();", EndpointClass)]
    [InlineData("dynamic result = new object(); return result.CreatedAtRoute();", "CreatedAtRoute")]
    [InlineData("return TypedResults.Ok(1);", "Ok")]
    [InlineData("return CreatedAtRoute();", "CreatedAtRoute")]
    [InlineData("return TypedResults.CreatedAtRoute();", "CreatedAtRoute")]
    [InlineData("return TypedResults.CreatedAtRoute(routeName: Environment.MachineName);", "CreatedAtRoute")]
    [InlineData("return TypedResults.CreatedAtRoute(routeName: null);", "CreatedAtRoute")]
    [InlineData("""return TypedResults.CreatedAtRoute(routeName: "List" + /* keep */ "");""", "CreatedAtRoute")]
    public async Task RouteFixEditingStates(string body, string marker)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var document = workspace.AddEndpoint(EndpointClass, $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static IResult Handle() { {{body}} }
            private static IResult CreatedAtRoute() => TypedResults.NoContent();
            """);
        var diagnostic = await DiagnosticOnAsync(document, RouteNameDiagnostic, marker);

        (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "The mediator fixer declines stale arguments and unsupported message sources")]
    [InlineData("return TypedResults.NoContent();", EndpointClass)]
    [InlineData("return new Action(() => Accept(1));", "1")]
    [InlineData("return new ArgumentOutOfRangeException(nameof(token), 1, null);", "1")]
    [InlineData("dynamic other = bus; return other.QueryAsync(1, token);", "1")]
    [InlineData("return Identity(1);", "1")]
    [InlineData("return Fake.QueryAsync(1, token);", "1")]
    [InlineData("return bus.QueryAsync(Message(), token);", "token")]
    [InlineData("return bus.QueryAsync(Message(), token);", "Message()")]
    public async Task MapperFixEditingStates(string body, string marker)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var document = workspace.AddEndpoint(EndpointClass, $$"""
            public void Map(EndpointMapBuilder builder) { }
            private static object Handle(IMediator bus, CancellationToken token) { {{body}} }
            private sealed record ListQuery : IQuery<Result>;
            private static ListQuery Message() => new();
            private static object Identity(int value) => value;
            private static void Accept(int _) { }
            private static class Fake
            {
                internal static object QueryAsync(int value, CancellationToken token) => value;
            }
            """);
        var diagnostic = await DiagnosticOnAsync(document, MapperDiagnostic, marker);

        (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Removing authorization preserves conditional statements and unrelated calls")]
    [InlineData("var route = builder.MapGet(builder.Route, Handler);", EndpointClass)]
    [InlineData("dynamic item = builder; item.RequireAuthorization();", "RequireAuthorization")]
    [InlineData("builder.MapGet(builder.Route, Handler);", "MapGet")]
    [InlineData("""builder.MapGet(builder.Route, Handler).RequireAuthorization("named");""", "RequireAuthorization")]
    [InlineData("var route = builder.MapGet(builder.Route, Handler); if (Environment.TickCount > 0) route.RequireAuthorization();", "RequireAuthorization")]
    [InlineData("builder.Group.RequireAuthorization();", "RequireAuthorization")]
    public async Task AuthorizationFixEditingStates(string map, string marker)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var document = workspace.AddEndpoint(EndpointClass, $$"""
            public void Map(EndpointMapBuilder builder) { {{map}} }
            private static IResult Handler() => TypedResults.NoContent();
            """);
        var properties = ImmutableDictionary<string, string?>.Empty.Add("Fix", "true");
        var diagnostic = await DiagnosticOnAsync(document, RedundantAuthorizationDiagnostic, marker, properties);

        (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A stale declaration target cannot rename a type or move it to an invalid namespace")]
    [InlineData(EndpointSuffixDiagnostic, null)]
    [InlineData(EndpointSuffixDiagnostic, EndpointClass)]
    [InlineData(EndpointSuffixDiagnostic, "list-endpoint")]
    [InlineData(EndpointSuffixDiagnostic, "ExistingEndpoint")]
    [InlineData(EndpointLayoutDiagnostic, "Sample.Presentation.Features.Widgets.Read.List")]
    [InlineData(EndpointLayoutDiagnostic, "Sample.Presentation.Features.Widgets.Read.list-endpoint")]
    public async Task DeclarationFixEditingStates(string id, string? target)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var document = workspace.AddEndpoint(EndpointClass, SimpleMap);
        workspace.Add("Features/Widgets/Read/List/ExistingEndpoint.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed class ExistingEndpoint;
            """);
        document = workspace.Project.GetDocument(document.Id)!;
        var properties = ImmutableDictionary<string, string?>.Empty.Add("Target", target);
        var diagnostic = await DiagnosticOnAsync(document, id, EndpointClass, properties);

        (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
    }

    private static async Task<Diagnostic> DiagnosticOnAsync(Document document, string id, string marker,
        ImmutableDictionary<string, string?>? properties = null)
    {
        var text = (await document.GetTextAsync(HttpWorkspace.Token)).ToString();
        var tree = (await document.GetSyntaxTreeAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var span = new TextSpan(text.IndexOf(marker, StringComparison.Ordinal), marker.Length);
        var descriptor = new HttpArchitectureAnalyzer().SupportedDiagnostics.Single(rule => rule.Id == id);
        return Diagnostic.Create(descriptor, Location.Create(tree, span), properties);
    }
}
