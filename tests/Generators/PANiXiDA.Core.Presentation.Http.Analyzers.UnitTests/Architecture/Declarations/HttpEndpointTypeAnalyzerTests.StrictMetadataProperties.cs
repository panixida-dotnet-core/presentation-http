using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Theory(DisplayName = "Strict reflection metadata uses the public instance value and verifies initializer immutability")]
    [InlineData("""public new string Name { get; } = nameof(ListEndpoint);""", true)]
    [InlineData("""public new string Name { get; } = nameof(ListEndpoint); public ListEndpoint() { _ = Name; }""", true)]
    [InlineData("""public new string Name { get; } = nameof(ListEndpoint); public ListEndpoint() { var cache = new System.Collections.Generic.Dictionary<string, ListEndpoint>(); cache[Name] = this; }""", true)]
    [InlineData("""public new string Name { get; } = nameof(ListEndpoint); public ListEndpoint() => Name = "Other";""", false)]
    [InlineData("""public new string Name { get; } = nameof(ListEndpoint); public ListEndpoint() => (this.Name) = "Other";""", false)]
    [InlineData("""public new string Name { get; } = nameof(ListEndpoint); public ListEndpoint() => (Name, _) = ("Other", 0);""", false)]
    [InlineData("""public new string Name { get; init; } = nameof(ListEndpoint);""", false)]
    [InlineData("""public new string Name { get; private set; } = nameof(ListEndpoint);""", false)]
    [InlineData("""public new string Name { get => nameof(ListEndpoint); set { } }""", true)]
    [InlineData("""public new string Name { set { } }""", false)]
    [InlineData("""public new static string Name => string.Concat("Invalid", " ");""", true)]
    [InlineData("""public new string Name => "/widgets";""", false)]
    [InlineData("""public new string Name => null!;""", false)]
    [InlineData("""public new string Name { get { var value = nameof(ListEndpoint); return value; } }""", false)]
    [InlineData("""public new string Name { get { GC.KeepAlive(this); return nameof(ListEndpoint); } }""", false)]
    [InlineData("""public new string Name { get { throw new InvalidOperationException(); } }""", false)]
    public async Task EffectiveMetadataProperty(string member, bool valid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, $$"""
            namespace {{StrictMetadataNamespace}};

            internal abstract class EndpointBase : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "BasedEndpoint";
                public string Route => "/";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class ListEndpoint : EndpointBase
            {
                {{member}}
            }
            """);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;

        (await StrictDiagnosticsAsync(compilation, workspace)).Select(diagnostic => diagnostic.Id)
            .ShouldBe(valid ? [] : [HttpDiagnosticIds.MetadataFormat]);
    }

    [Fact(DisplayName = "Strict metadata follows reflection instead of interface dispatch and rejects unreadable metadata")]
    public async Task ReflectionMetadataProperties()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, $$"""
            namespace {{StrictMetadataNamespace}};

            internal sealed class IndexedEndpoint : IEndpoint<WidgetsEndpoints>
            {
                string IEndpoint.Name => "Indexed";
                [System.Runtime.CompilerServices.IndexerName("Name")]
                public string this[int index] => "Indexed";

                public string Route => "/";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class PublicEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "Public";
                string IEndpoint.Name => Environment.MachineName;

                public string Route => "/";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class ConvertedEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "Converted";
                public string Summary => "List widgets";
                string IEndpoint.Route => "/";
                public ConvertedValue Route => "/";

                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class NumericEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "Numeric";
                public string Route => "/";
                public int Summary => 42;
                string IEndpoint.Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class ConvertedValue
            {
                public static implicit operator ConvertedValue(string value) => new();
            }
            """);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;

        var diagnostics = (await StrictDiagnosticsAsync(compilation, workspace)).Select(diagnostic => diagnostic.GetMessage()).Order();
        diagnostics.ShouldBe(
        [
            "Write 'ConvertedEndpoint.Route' as a public instance property with a statically known string value and account for the published HTTP contract",
            "Write 'IndexedEndpoint.Name' as a public instance property with a statically known string value and account for the published HTTP contract",
            "Write 'NumericEndpoint.Summary' as a public instance property with a statically known string value and account for the published HTTP contract"
        ]);
    }

    [Theory(DisplayName = "Strict proof requires an inspectable getter for metadata inherited from a compiled base")]
    [InlineData("", false)]
    [InlineData("""public override string Route => "/";""", true)]
    public async Task StrictMetadataFromCompiledBase(string member, bool valid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, $$"""
            namespace {{StrictMetadataNamespace}};

            internal sealed class ListEndpoint : ReferencedEndpoint, IEndpoint<WidgetsEndpoints>
            {
                public override string Name => "ListWidgets";
                public override string Summary => "List widgets";
                {{member}}
            }
            """);

        var source = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var external = CSharpCompilation.Create("ReferencedEndpoints",
            [CSharpSyntaxTree.ParseText("""
                using PANiXiDA.Core.Presentation.Http.Endpoints;

                public abstract class ReferencedEndpoint : IEndpoint
                {
                    public virtual string Name => "Base";
                    public virtual string Route => "/";
                    public virtual string Summary => "List widgets";
                    public void Map(EndpointMapBuilder builder) { }
                }
                """, cancellationToken: HttpWorkspace.Token)], source.References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        var emit = external.Emit(image, cancellationToken: HttpWorkspace.Token);
        emit.Success.ShouldBeTrue();
        var compilation = source.AddReferences(MetadataReference.CreateFromImage(image.ToArray()));

        var diagnostics = await StrictDiagnosticsAsync(compilation, workspace);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(valid ? [] : [HttpDiagnosticIds.MetadataFormat]);
        if (!valid)
        {
            diagnostics.ShouldHaveSingleItem().GetMessage().ShouldContain("ListEndpoint.Route");
        }
    }
}
