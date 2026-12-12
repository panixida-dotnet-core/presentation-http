using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Layout;

public sealed class HttpConventionsTests
{
    [Theory(DisplayName = "A project directory constrains the folders that can supply an HTTP namespace")]
    [InlineData("/project/app/Features/Widgets/Read/ListEndpoint.cs", "Sample.Presentation.Features.Widgets.Read")]
    [InlineData("/project/app/features/Widgets/Read/ListEndpoint.cs", "Sample.Presentation.Features.Widgets.Read")]
    [InlineData("/project/app/Features/Widgets/Read/List.Part/ListEndpoint.cs", null)]
    [InlineData("/project/app/Features//Widgets/Read/ListEndpoint.cs", null)]
    [InlineData("/project/app/Areas/Features/Widgets/Read/ListEndpoint.cs", null)]
    [InlineData("/project/outside/Features/Widgets/Read/ListEndpoint.cs", null)]
    public void ProjectLayout(string path, string? expected)
    {
        var conventions = new HttpConventions("Sample.Presentation", "/project/app");

        conventions.FileNamespace(path).ShouldBe(expected);
    }

    [Fact(DisplayName = "Layout checks handle an unnamed assembly and paths without a directory")]
    public void NamelessAssemblyAndDocument()
    {
        var conventions = new HttpConventions(null, null);

        conventions.RootNamespace.ShouldBeEmpty();
        HttpConventions.Directory("Endpoint.cs").ShouldBeEmpty();
        HttpConventions.Directory(@"Features\Widgets\Endpoint.cs").ShouldBe("Features/Widgets");
    }

    [Theory(DisplayName = "HTTP slices require a Read or Write scenario")]
    [InlineData("Read.Show", true)]
    [InlineData("Write.Save", true)]
    [InlineData("Read", false)]
    [InlineData("Queries.Show", false)]
    public async Task SliceFolders(string folder, bool expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/Container.cs", "namespace Sample.Presentation.Features.Widgets; class Container;");
        var document = workspace.Add("Features/Widgets/Endpoint.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.{{folder}};
            class Sample;
            """);
        var compilation = (await document.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var group = compilation.GetTypeByMetadataName("Sample.Presentation.Features.Widgets.Container").ShouldNotBeNull();
        var type = compilation.GetTypeByMetadataName($"Sample.Presentation.Features.Widgets.{folder}.Sample").ShouldNotBeNull();

        HttpConventions.IsSlice(type.ContainingNamespace.ToDisplayString(), group.ContainingNamespace).ShouldBe(expected);
    }
}
