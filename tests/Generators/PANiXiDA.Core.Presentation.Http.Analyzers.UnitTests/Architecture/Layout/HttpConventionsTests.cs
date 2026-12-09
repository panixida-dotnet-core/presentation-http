using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Layout;

public sealed class HttpConventionsTests
{
    [Theory(DisplayName = "A project directory constrains the folders that can supply an HTTP namespace")]
    [InlineData("app/Features/Widgets/Read/ListEndpoint.cs", "Sample.Presentation.Features.Widgets.Read")]
    [InlineData("app/Areas/Features/Widgets/Read/ListEndpoint.cs", null)]
    [InlineData("outside/Features/Widgets/Read/ListEndpoint.cs", null)]
    public async Task ProjectLayout(string path, string? expected)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project/app");
        var document = workspace.Add(path, "class Endpoint;");
        var tree = (await document.GetSyntaxTreeAsync(HttpWorkspace.Token))!;
        var compilation = (await document.Project.GetCompilationAsync(HttpWorkspace.Token))!;

        var conventions = HttpConventions.For(document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider, tree, compilation);

        conventions.FileNamespace(tree.FilePath).ShouldBe(expected);
    }

    [Fact(DisplayName = "Layout checks can read a compilation that has no assembly name or directory")]
    public async Task NamelessCompilationAndDocument()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Endpoint.cs", "class Endpoint;");
        var tree = (await document.GetSyntaxTreeAsync(HttpWorkspace.Token))!;
        var compilation = CSharpCompilation.Create(null, [tree]);

        var conventions = HttpConventions.For(document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider, tree, compilation);

        conventions.RootNamespace.ShouldBeEmpty();
        conventions.Enabled.ShouldBeTrue();
        HttpConventions.Directory("Endpoint.cs").ShouldBeEmpty();
        HttpConventions.Directory(@"Features\Widgets\Endpoint.cs").ShouldBe("Features/Widgets");
    }

    [Theory(DisplayName = "Only configured read and write paths are HTTP slices")]
    [InlineData("Reads.Show", true)]
    [InlineData("Writes.Save", true)]
    [InlineData("Reads", false)]
    [InlineData("Other.Show", false)]
    public async Task ConfiguredSliceFolders(string folder, bool expected)
    {
        using var workspace = new HttpWorkspace("""
            panixida_http.architecture = true
            panixida_http.read_folder = Reads
            panixida_http.write_folder = Writes
            """);
        workspace.Add("Features/Widgets/Container.cs", "namespace Sample.Presentation.Features.Widgets; class Container;");
        var document = workspace.Add("Features/Widgets/Endpoint.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.{{folder}};
            class Sample;
            """);
        var tree = (await document.GetSyntaxTreeAsync(HttpWorkspace.Token))!;
        var compilation = (await document.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var group = compilation.GetTypeByMetadataName("Sample.Presentation.Features.Widgets.Container").ShouldNotBeNull();
        var type = compilation.GetTypeByMetadataName($"Sample.Presentation.Features.Widgets.{folder}.Sample").ShouldNotBeNull();

        var conventions = HttpConventions.For(document.Project.AnalyzerOptions.AnalyzerConfigOptionsProvider, tree, compilation);

        conventions.IsSlice(type.ContainingNamespace, group.ContainingNamespace).ShouldBe(expected);
    }
}
