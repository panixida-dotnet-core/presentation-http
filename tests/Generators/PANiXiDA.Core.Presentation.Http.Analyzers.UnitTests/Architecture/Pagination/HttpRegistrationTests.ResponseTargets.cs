using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An empty result uses a response status proven through the original HTTP handler input")]
    [InlineData("HttpResponse", "input.StatusCode = 404;", false)]
    [InlineData("HttpResponse", "input = new DefaultHttpContext().Response; input.StatusCode = 404;", true)]
    [InlineData("DefaultHttpContext", "input.Response.StatusCode = 404;", true)]
    public async Task PaginationFromResponseInput(string input, string statements, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, {{input}} input, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{statements}}
                return Results.Empty;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }

    [Fact(DisplayName = "A new custom context may still forward writes to the current response")]
    public async Task PaginationFromForwardedContextResponse()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                context.Response.StatusCode = 404;
                new ForwardingContext(context).Response.StatusCode = 200;
                return Results.Empty;
            }

            private sealed class ForwardingContext(HttpContext context) : HttpContext
            {
                public override Microsoft.AspNetCore.Http.Features.IFeatureCollection Features => context.Features;
                public override HttpRequest Request => context.Request;
                public override HttpResponse Response => context.Response;
                public override ConnectionInfo Connection => context.Connection;
                public override WebSocketManager WebSockets => context.WebSockets;
                public override System.Security.Claims.ClaimsPrincipal User { get => context.User; set => context.User = value; }
                public override System.Collections.Generic.IDictionary<object, object?> Items { get => context.Items; set => context.Items = value; }
                public override IServiceProvider RequestServices { get => context.RequestServices; set => context.RequestServices = value; }
                public override CancellationToken RequestAborted { get => context.RequestAborted; set => context.RequestAborted = value; }
                public override string TraceIdentifier { get => context.TraceIdentifier; set => context.TraceIdentifier = value; }
                public override ISession Session { get => context.Session; set => context.Session = value; }
                public override void Abort() => context.Abort();
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe("PHTTP017");
    }
}
