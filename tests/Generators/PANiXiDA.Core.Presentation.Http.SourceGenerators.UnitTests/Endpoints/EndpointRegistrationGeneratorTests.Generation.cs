using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

using PANiXiDA.Core.Presentation.Http.DependencyInjection;

using System.Runtime.Loader;

namespace PANiXiDA.Core.Presentation.Http.SourceGenerators.UnitTests.Endpoints;

public sealed partial class EndpointRegistrationGeneratorTests
{
    [Fact(DisplayName = "Generated endpoint registrations replace discovery and activation with direct factories")]
    public void Generate_ShouldCreateDirectFactories()
    {
        const string source = """
            using Asp.Versioning;
            using Microsoft.AspNetCore.Routing;
            using PANiXiDA.Core.Presentation.Http.Endpoints;
            public sealed class Dependency { }
            public sealed class Group(Dependency dependency) : IEndpointGroup
            {
                public string Route => "/test";
                public string Name => "Test";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            public sealed class Endpoint(Dependency dependency) : IEndpoint<Group>
            {
                public string Route => "/";
                public string Name => "Get";
                public string Summary => "Gets a value.";
                public void Map(EndpointMapBuilder builder) { }
            }
            """;

        var (result, _) = Compile(source);
        var generated = result.GeneratedTrees
            .Single()
            .GetText(TestContext.Current.CancellationToken)
            .ToString();

        generated.ShouldContain("new global::Group(");
        generated.ShouldContain("new global::Endpoint(");
        generated.ShouldContain("GetRequiredService<global::Dependency>");
        generated.ShouldNotContain("GetTypes(");
        generated.ShouldNotContain("GetInterfaces(");
        generated.ShouldNotContain("ActivatorUtilities.CreateInstance");
    }

    [Fact(DisplayName = "Endpoint generator discovers inherited contracts and deduplicates partial types in runtime name order")]
    public void Generate_ShouldPreserveDiscoveryRules()
    {
        const string source = """
            using Asp.Versioning;
            using Microsoft.AspNetCore.Routing;
            using PANiXiDA.Core.Presentation.Http.Endpoints;
            public abstract class GroupBase : IEndpointGroup
            {
                public string Route => "/";
                public string Name => "Group";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            public class ZGroup : GroupBase { }
            public class Container { internal class Nested : GroupBase { } }
            public class ContainerAfter : GroupBase { }
            public abstract class EndpointBase<T> : IEndpoint<T> where T : IEndpointGroup
            {
                public string Route => "/";
                public string Name => "Get";
                public string Summary => "Gets a value.";
                public void Map(EndpointMapBuilder builder) { }
            }
            public partial class AEndpoint : EndpointBase<ZGroup> { }
            public partial class AEndpoint : EndpointBase<ZGroup> { }
            public class ZEndpoint : EndpointBase<ZGroup> { }
            public interface IUnused : IEndpoint<ZGroup> { }
            public class Unrelated { }
            """;

        var (result, _) = Compile(source);
        var generated = result.GeneratedTrees
            .Single()
            .GetText(TestContext.Current.CancellationToken)
            .ToString();

        generated.ShouldNotContain("new global::GroupBase");
        generated.ShouldNotContain("new global::Unrelated");
        generated.Split("new global::AEndpoint()").Length.ShouldBe(2);
        generated.IndexOf("new global::AEndpoint()", StringComparison.Ordinal)
            .ShouldBeLessThan(generated.IndexOf("new global::ZEndpoint()", StringComparison.Ordinal));
        generated.IndexOf("new global::Container.Nested()", StringComparison.Ordinal)
            .ShouldBeLessThan(generated.IndexOf("new global::ContainerAfter()", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "Generated factories initialize an untouched assembly and resolve keyed and optional constructor dependencies")]
    [InlineData(false, "services3fallback")]
    [InlineData(true, "registered3fallback")]
    public void GeneratedRegistration_ShouldInitializeAssemblyAndResolveDependencies(
        bool registerOverride,
        string expected)
    {
        var source = GroupBaseSource + """
            public sealed class Group : Base
            {
                private readonly System.Collections.Generic.List<string> calls;
                public Group() { throw new System.InvalidOperationException("Wrong constructor"); }
                [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
                public Group(
                    [Microsoft.Extensions.DependencyInjection.FromKeyedServices("calls")] System.Collections.Generic.List<string> calls,
                    string tag = "services",
                    int count = 3,
                    [Microsoft.Extensions.DependencyInjection.FromKeyedServices("missing")] string keyed = "fallback")
                {
                    this.calls = calls;
                    calls.Add(tag + count + keyed);
                }
                public override void Map(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints)
                {
                    calls.Add("mapped");
                }
            }
            """;
        var (_, compilation) = Compile(source);
        using var stream = new MemoryStream();
        compilation
            .Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success
            .ShouldBeTrue();
        stream.Position = 0;
        var loadContext = new AssemblyLoadContext(Guid.NewGuid().ToString(), isCollectible: true);
        var calls = new List<string>();
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddHttp(builder.Configuration);
        builder.Services.AddKeyedSingleton("calls", calls);
        if (registerOverride)
        {
            builder.Services.AddSingleton("registered");
        }
        using var app = builder.Build();

        try
        {
            var assembly = loadContext.LoadFromStream(stream);

            app.UseHttp(assembly);

            calls.ShouldBe([expected, "mapped"]);
        }
        finally
        {
            loadContext.Unload();
        }
    }

    [Fact(DisplayName = "Endpoint generator supports escaped type names and constructors initializing required members")]
    public void Generate_ShouldSupportEscapedTypesAndRequiredMembers()
    {
        var source = GroupBaseSource + """
            namespace @event
            {
                public class @class : Base
                {
                    public required string NameOverride { get; init; }
                    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
                    public @class(string? value = null) { NameOverride = value ?? "default"; }
                }
            }
            """;

        var (result, _) = Compile(source);

        result.GeneratedTrees
            .Single()
            .GetText(TestContext.Current.CancellationToken)
            .ToString()
            .ShouldContain("new global::@event.@class(");
    }
}
