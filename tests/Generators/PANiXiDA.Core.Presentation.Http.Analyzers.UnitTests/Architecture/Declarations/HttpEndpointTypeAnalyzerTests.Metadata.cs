using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Theory(DisplayName = "HTTP metadata requires provable class values and applies format rules to known struct values")]
    [InlineData(SourceExtension, false)]
    [InlineData(GeneratedExtension, false)]
    [InlineData(SourceExtension, true)]
    public async Task MetadataFormat(string extension, bool useGenerator)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var compilation = await CompileAsync(workspace, useGenerator, (WidgetsScenario + extension, """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal abstract class EndpointBase : IEndpoint<WidgetsEndpoints>
            {
                public string Name => nameof(ValidEndpoint);
                public string Route => "/";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class ValidEndpoint : EndpointBase;
            internal sealed class InvalidEndpoint : EndpointBase
            {
                private const string Segment = "UpperCase";
                public new string Route { get; } = "/" + Segment;
                public new string Name => null!;
                public new string Summary => "";
            }

            internal sealed class PublicInsteadOfExplicitEndpoint : EndpointBase, IEndpoint<WidgetsEndpoints>, IEndpoint
            {
                string IEndpoint.Name => "GoodName";
                public new string Name => "bad name";
                public new string Summary => "  ";
            }

            internal sealed class ExplicitMetadataEndpoint : IEndpoint<WidgetsEndpoints>
            {
                string IEndpoint.Name => "ExplicitName";
                string IEndpoint.Route => "/explicit-route";
                string IEndpoint.Summary => "Explicit summary";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class RuntimeMetadataEndpoint : EndpointBase
            {
                public new string Name { get => string.Concat("List", "Widgets"); }
                public new string Route { get { return "/" + (Environment.GetEnvironmentVariable("SEGMENT") ?? "widgets"); } }
                public new string Summary => "List " + Environment.MachineName;
            }

            internal sealed class ConfiguredEndpoint : EndpointBase
            {
                public ConfiguredEndpoint() { Name = string.Concat("Configured", "Endpoint"); }
                public new string Name { get; }
            }

            internal sealed class DefaultedEndpoint : EndpointBase { public new string Name { get; } }
            internal abstract class InvalidRoute : EndpointBase { public new string Route => "/UpperCase"; }
            internal sealed class InheritedMetadataEndpoint : InvalidRoute;

            internal readonly struct StructMetadataEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/UpperCase";
                public string Name => nameof(StructMetadataEndpoint);
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal readonly struct StructMetadataGroup : IEndpointGroup
            {
                public ApiVersion ApiVersion => new(1, 0);
                public string Route => "/widgets";
                public string Name => "";
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            """));
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);
        var metadata = diagnostics.Where(diagnostic => diagnostic.Id == HttpDiagnosticIds.MetadataFormat)
            .Select(diagnostic => diagnostic.GetMessage()).ToArray();

        metadata.Length.ShouldBe(16);
        metadata.Count(message => message.Contains("'InvalidEndpoint.", StringComparison.Ordinal)).ShouldBe(3);
        metadata.Count(message => message.Contains("'PublicInsteadOfExplicitEndpoint.", StringComparison.Ordinal)).ShouldBe(2);
        metadata.Count(message => message.Contains("'ExplicitMetadataEndpoint.", StringComparison.Ordinal)).ShouldBe(3);
        metadata.Count(message => message.Contains("'RuntimeMetadataEndpoint.", StringComparison.Ordinal)).ShouldBe(3);
        metadata.ShouldContain(message => message.Contains("'ConfiguredEndpoint.Name'", StringComparison.Ordinal));
        metadata.ShouldContain(message => message.Contains("'DefaultedEndpoint.Name'", StringComparison.Ordinal));
        metadata.ShouldContain(message => message.Contains("'InheritedMetadataEndpoint.Route'", StringComparison.Ordinal));
        metadata.ShouldContain(message => message.Contains("'StructMetadataEndpoint.Route'", StringComparison.Ordinal));
        metadata.ShouldContain(message => message.Contains("'StructMetadataGroup.Name'", StringComparison.Ordinal));
    }
}
