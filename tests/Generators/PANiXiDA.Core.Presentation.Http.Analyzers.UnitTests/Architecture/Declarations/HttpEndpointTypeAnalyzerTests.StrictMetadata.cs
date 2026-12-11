using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    private const string StrictMetadataNamespace = "Sample.Presentation.Features.Widgets.Read.List";

    [Theory(DisplayName = "Metadata requirements apply to authored and generated code without configuration")]
    [InlineData(SourceExtension, false)]
    [InlineData(GeneratedExtension, false)]
    [InlineData(SourceExtension, true)]
    public async Task StrictMetadataSource(string extension, bool useGenerator)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var compilation = await CompileAsync(workspace, useGenerator, (WidgetsScenario + extension, """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal abstract class BaseEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public virtual string Route => "/";
                public string Name => nameof(ValidEndpoint);
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }

            internal sealed class ValidEndpoint : BaseEndpoint
            {
                private const string Segment = "widgets";

                public override string Route { get; } = "/" + Segment + "/{id:guid}";
                public new string Summary
                {
                    get
                    {
                        const string Subject = "widgets";
                        return "List " + Subject;
                    }
                }
            }

            internal sealed class ComputedEndpoint : BaseEndpoint
            {
                public new string Summary => string.Concat("List ", "widgets");
            }

            internal sealed class IncorrectEndpoint : BaseEndpoint
            {
                public override string Route => "/Widgets";
                public new string Name => "";
            }

            internal sealed class ExplicitEndpoint : IEndpoint<WidgetsEndpoints>
            {
                string IEndpoint.Route => "/explicit";
                public string Name => "Explicit";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }
            }
            """));

        (await StrictDiagnosticsAsync(compilation, workspace)).Select(diagnostic => diagnostic.GetMessage()).Order().ShouldBe(
        [
            "Write 'ComputedEndpoint.Summary' as a public instance property with a statically known string value and account for the published HTTP contract",
            "Write 'ExplicitEndpoint.Route' as a public instance property with a statically known string value and account for the published HTTP contract",
            "Write 'IncorrectEndpoint.Name' as one PascalCase identifier and account for the published HTTP contract",
            "Write 'IncorrectEndpoint.Route' as a lowercase kebab-case route with lowercase parameter names and account for the published HTTP contract"
        ]);
    }

    private static async Task<IEnumerable<Diagnostic>> StrictDiagnosticsAsync(Compilation compilation, HttpWorkspace workspace) =>
        (await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions))
            .Where(diagnostic => diagnostic.Id is HttpDiagnosticIds.MetadataFormat or "AD0001");
}
