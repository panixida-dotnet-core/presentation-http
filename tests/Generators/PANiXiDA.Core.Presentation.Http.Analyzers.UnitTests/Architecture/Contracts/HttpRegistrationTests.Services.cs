using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Fact(DisplayName = "An inferred service and a FromServices parameter are excluded from request contracts")]
    public async Task ServiceParameters()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class ImplicitService;
            internal sealed class ExplicitService;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) => services.AddScoped<ImplicitService>();
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static NoContent Handle(ImplicitService one,
                [Microsoft.AspNetCore.Mvc.FromServices] ExplicitService two) => TypedResults.NoContent();
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Open-generic service registrations cover closed handler parameters")]
    public async Task OpenGenericServiceRegistration()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class OpenRepository<T>;
            internal sealed class ClosedRepository<T>;
            internal sealed class Item;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services)
                {
                    services.AddScoped(typeof(OpenRepository<>));
                    services.AddScoped<ClosedRepository<string>>();
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle);
                builder.MapPost(builder.Route, HandleRequest);
            }
            private static NoContent Handle(OpenRepository<Item> service) => TypedResults.NoContent();
            private static NoContent HandleRequest(ClosedRepository<int> input) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP009", "PANHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("ClosedRepository"));
    }

    [Fact(DisplayName = "A non-null service key does not suppress diagnostics for implicitly bound requests")]
    public async Task KeyedServiceBinding()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class KeyedWidget;
            internal sealed class DefaultWidget;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services)
                {
                    services.AddKeyedScoped<KeyedWidget>("special");
                    services.AddKeyedScoped<DefaultWidget>(null);
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, HandleServices);
                builder.MapPost(builder.Route, HandleRequest);
            }
            private static NoContent HandleServices(
                [Microsoft.Extensions.DependencyInjection.FromKeyedServices("special")] KeyedWidget service,
                DefaultWidget defaultService) => TypedResults.NoContent();
            private static NoContent HandleRequest(KeyedWidget body) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP009", "PANHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("KeyedWidget"));
    }

    [Theory(DisplayName = "The handler can take a service collection or explicitly bind a collection from the body")]
    [InlineData("")]
    [InlineData("services.AddScoped<WidgetService>();")]
    public async Task ServiceCollectionParameter(string registration)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", $$"""
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class WidgetService;
            internal sealed class BodyService;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services)
                {
                    services.AddScoped<BodyService>();
                    {{registration}}
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle);
            }
            private static NoContent Handle(System.Collections.Generic.IEnumerable<WidgetService> services) => TypedResults.NoContent();
            """);
        workspace.AddEndpoint("SaveEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapPost(builder.Route, HandleBody);
            }
            private static NoContent HandleBody(
                [Microsoft.AspNetCore.Mvc.FromBody] System.Collections.Generic.IEnumerable<BodyService> body) => TypedResults.NoContent();
            """, scenario: "Save", side: "Write");

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PANHTTP009", "PANHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("BodyService"));
    }
}
