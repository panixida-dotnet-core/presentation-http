using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Fact(DisplayName = "Struct endpoints retain format checks for known values and tolerate runtime metadata")]
    public async Task StructMetadataKeepsExistingChecks()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal partial struct LegacyEndpoint : IEndpoint<WidgetsEndpoints>
            {
                string IEndpoint.Route => "/Capitalized";
                public string Name { get; }
                public partial string Summary { get; }
                public void Map(EndpointMapBuilder builder) { }
            }

            internal partial struct LegacyEndpoint
            {
                public partial string Summary => "lowercase summary";
            }

            internal struct RuntimeEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route { get { return Environment.MachineName; } }
                public string Name { get => Environment.MachineName; }
                public string Summary { set { } }
                string IEndpoint.Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal struct InitializedEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public InitializedEndpoint() { Name = "Initialized"; }

                public string Route { get; } = string.Concat("/wid", "gets");
                public string Name { get; }
                public string Summary { get; set; }
                public void Map(EndpointMapBuilder builder) { }
            }

            internal struct IndexedEndpoint : IEndpoint<WidgetsEndpoints>
            {
                [System.Runtime.CompilerServices.IndexerName("Name")]
                public string this[int index] => "Indexed";

                string IEndpoint.Name => "Indexed";
                public extern string Route { get; }
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(
            [HttpDiagnosticIds.MetadataFormat, HttpDiagnosticIds.MetadataFormat, HttpDiagnosticIds.MetadataFormat], ignoreOrder: true);
        foreach (var property in new[] { "Route", "Name", "Summary" })
        {
            diagnostics.ShouldContain(diagnostic => diagnostic.GetMessage().Contains($"'LegacyEndpoint.{property}'", StringComparison.Ordinal));
        }
    }

    [Fact(DisplayName = "An incomplete struct endpoint can omit metadata while being edited")]
    public async Task IncompleteStructMetadata()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal readonly struct LegacyEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0535")).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Structs can inherit interface metadata declared in a referenced project or assembly")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StructInterfaceMetadataFromReference(bool emit)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal readonly struct LegacyEndpoint : IReferencedMetadata, IEndpoint<WidgetsEndpoints>
            {
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }
            """);
        var source = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var library = CSharpCompilation.Create("ReferencedMetadata",
            [CSharpSyntaxTree.ParseText("""
                using PANiXiDA.Core.Presentation.Http.Endpoints;

                public interface IReferencedMetadata : IEndpoint
                {
                    string IEndpoint.Name => "LegacyEndpoint";
                    string IEndpoint.Route => "/";
                }
                """, cancellationToken: HttpWorkspace.Token)], source.References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var image = new MemoryStream();
        MetadataReference reference = library.ToMetadataReference();
        if (emit)
        {
            library.Emit(image, cancellationToken: HttpWorkspace.Token).Success.ShouldBeTrue();
            reference = MetadataReference.CreateFromImage(image.ToArray());
        }

        (await HttpWorkspace.AnalyzeAsync(source.AddReferences(reference), workspace.Project.AnalyzerOptions)).ShouldBeEmpty();
    }
}
