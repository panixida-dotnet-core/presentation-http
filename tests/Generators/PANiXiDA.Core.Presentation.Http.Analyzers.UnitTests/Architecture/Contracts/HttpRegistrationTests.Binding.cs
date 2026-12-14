using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Fact(DisplayName = "A mapper delegate used by an endpoint must be placed in the endpoint scenario")]
    public async Task MapperDelegateColocation()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Features/Widgets/Read/List/ExternalMapper.cs", """
            namespace Sample.Presentation.Other;
            internal delegate int ExternalMapper();
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static IResult Handle(Sample.Presentation.Other.ExternalMapper mapper) => TypedResults.Ok(mapper());
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP011");
        diagnostic.GetMessage().ShouldContain("ExternalMapper");
    }

    [Theory(DisplayName = "Referenced generic services use DI unless explicitly bound to the request")]
    [InlineData("System.Collections.Generic.IComparer", true, "", false)]
    [InlineData("System.Collections.Generic.IComparer", true, "[Microsoft.AspNetCore.Mvc.FromBody]", true)]
    [InlineData("Microsoft.Extensions.Logging.ILogger", false, "", false)]
    [InlineData("Microsoft.Extensions.Logging.ILogger", false, "[Microsoft.AspNetCore.Mvc.FromBody]", true)]
    public async Task ExternalGenericService(string service, bool register, string binding, bool request)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var serviceType = service + "<WidgetContract>";
        var registration = register ? $"services.AddScoped<{serviceType}>();" : "";
        workspace.Add("Services.cs", $$"""
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class WidgetContract;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) { {{registration}} }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static NoContent Handle({{binding}} {{serviceType}} value) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(request ? ["PHTTP009", "PHTTP011"] : []);
    }

    [Fact(DisplayName = "Explicit body binding takes precedence over an inferred service")]
    public async Task ExplicitRequestBindingBeforeServices()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed record Input(string Name);
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) => services.AddScoped<Input>();
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static NoContent Handle([Microsoft.AspNetCore.Mvc.FromBody] Input input) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP009", "PHTTP011"]);
    }

    [Fact(DisplayName = "An inline handler produces one diagnostic per violating invocation")]
    public async Task InlineHandlerDiagnostics()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, async (IMediator bus, CancellationToken cancellationToken) =>
                {
                    await bus.QueryAsync(new ListQuery(), cancellationToken);
                    return TypedResults.CreatedAtRoute(routeName: "List");
                });
            """);
        workspace.Add("ListQuery.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ListQuery : IQuery<Result>;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP012", "PHTTP013"]);
    }

    [Theory(DisplayName = "IResult handlers enforce response conventions on their returned payloads")]
    [InlineData("TypedResults.Ok(new Payload())")]
    [InlineData("Results.Ok(new Payload())")]
    [InlineData("Read().ToHttpResult(onSuccess: _ => TypedResults.CreatedAtRoute(routeName: new ListEndpoint().Name, value: new Payload()))")]
    [InlineData("Read().ToHttpResult(onSuccess: CreateResult)")]
    [InlineData("Read().ToHttpResult(onSuccess: true ? CreateResult : _ => TypedResults.Ok(0))")]
    public async Task ResponsePayloadFromMappedHandler(string result)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Payload.cs", """
            namespace Sample.Presentation;
            internal sealed record Payload;
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static IResult Handle() => {{result}};
            private static Result<int> Read() => throw new NotImplementedException();
            private static IResult CreateResult(int value) => TypedResults.Ok(new Payload());
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP010", "PHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("Payload"));
    }

    [Fact(DisplayName = "Open handler type parameters and framework-bound arrays are not request DTOs")]
    public async Task GenericHandlerParameters()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle<int>);
            private static NoContent Handle<T>(T[] request) => TypedResults.NoContent();
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
