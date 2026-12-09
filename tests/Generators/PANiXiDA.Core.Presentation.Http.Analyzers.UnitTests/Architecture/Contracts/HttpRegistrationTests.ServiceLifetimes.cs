using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Array parameters use exact service registrations unless the handler binds them from the request")]
    [InlineData("services.AddSingleton(Array.Empty<WidgetService>());", "", false)]
    [InlineData("services.AddSingleton(Array.Empty<WidgetService>());", "[Microsoft.AspNetCore.Mvc.FromBody] ", true)]
    [InlineData("services.AddSingleton<WidgetService>();", "", true)]
    public async Task RegisteredArrayServices(string registration, string binding, bool isRequest)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", $$"""
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class WidgetService;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) { {{registration}} }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapPost(builder.Route, Handle);
            private static NoContent Handle({{binding}}WidgetService[] services) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(isRequest ? ["PHTTP009", "PHTTP011"] : []);
    }

    [Theory(DisplayName = "Each service lifetime excludes services registered for implicit binding")]
    [InlineData("services.AddSingleton<WidgetService>()")]
    [InlineData("services.AddScoped<WidgetService>()")]
    [InlineData("services.AddTransient<WidgetService>()")]
    [InlineData("services.TryAddSingleton<WidgetService>()")]
    [InlineData("services.TryAddScoped<WidgetService>()")]
    [InlineData("services.TryAddTransient<WidgetService>()")]
    [InlineData("services.TryAddSingleton(typeof(WidgetService))")]
    [InlineData("services.TryAddScoped(typeof(WidgetService))")]
    [InlineData("services.TryAddTransient(typeof(WidgetService))")]
    [InlineData("services.AddKeyedSingleton<WidgetService>(null)")]
    [InlineData("services.AddKeyedScoped<WidgetService>(null)")]
    [InlineData("services.AddKeyedTransient<WidgetService>(null)")]
    [InlineData("services.TryAddKeyedSingleton<WidgetService>(null)")]
    [InlineData("services.TryAddKeyedScoped<WidgetService>(null)")]
    [InlineData("services.TryAddKeyedTransient<WidgetService>(null)")]
    [InlineData("services.TryAddKeyedSingleton(typeof(WidgetService), null)")]
    public async Task ImplicitServicesForEveryLifetime(string registration)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", $$"""
            using Microsoft.Extensions.DependencyInjection;
            using Microsoft.Extensions.DependencyInjection.Extensions;
            namespace Sample.Presentation;
            internal sealed class WidgetService;
            internal sealed class UnregisteredWidget;
            internal static class Modules
            {
                internal static void Add(IServiceCollection services) => {{registration}};
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle);
                builder.MapPost(builder.Route, HandleRequest);
            }
            private static NoContent Handle(WidgetService service) => TypedResults.NoContent();
            private static NoContent HandleRequest(UnregisteredWidget request) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP009", "PHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("UnregisteredWidget"));
    }

    [Fact(DisplayName = "A matching method name outside the framework does not register a service")]
    public async Task CustomRegistrationMethodDoesNotChangeRequestBinding()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", """
            namespace Sample.Presentation;
            internal sealed class Widget;
            internal static class Modules
            {
                internal static void AddTransient<T>() { }
                internal static void Add() => AddTransient<Widget>();
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static NoContent Handle(Widget request) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP009", "PHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("Widget"));
    }

    [Theory(DisplayName = "Service binding requires a statically identifiable registration")]
    [InlineData("services.AddScoped(GetServiceType());")]
    [InlineData("services?.AddScoped<WidgetService>();")]
    public async Task DynamicServiceRegistration(string registration)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add("Services.cs", $$"""
            using Microsoft.Extensions.DependencyInjection;
            namespace Sample.Presentation;
            internal sealed class WidgetService;
            internal static class Modules
            {
                private static Type GetServiceType() => typeof(WidgetService);
                internal static void Add(IServiceCollection services) { {{registration}} }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static NoContent Handle(WidgetService request) => TypedResults.NoContent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP009", "PHTTP011"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("WidgetService"));
    }
}
