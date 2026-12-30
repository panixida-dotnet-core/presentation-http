using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Theory(DisplayName = "HTTP endpoints, requests, responses and mappers must be internal")]
    [InlineData("public", true)]
    [InlineData("internal", false)]
    public async Task FeatureVisibility(string accessibility, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(accessibility: "public");
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) { }", modifiers: accessibility + " sealed");
        workspace.Add(WidgetsScenario + SourceExtension, $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;

            {{accessibility}} sealed record ListRequest(int Page);
            {{accessibility}} sealed record class ListResponse<T>(T Item);
            {{accessibility}} static partial class ListMapper;
            """);
        workspace.Add(WidgetsScenario + GeneratedExtension, """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            static partial class ListMapper;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        if (invalid)
        {
            diagnostics.Select(Identifier).Order().ShouldBe(["ListEndpoint", "ListMapper", "ListRequest", "ListResponse"]);
            diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.FeatureVisibility
                && diagnostic.Severity == DiagnosticSeverity.Warning
                && !diagnostic.Location.SourceTree!.FilePath.EndsWith(GeneratedExtension, StringComparison.Ordinal));
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Feature visibility checks declared accessibility on nested classes and exact namespace segments")]
    public async Task FeatureVisibilityScope()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Types.cs", """
            namespace Sample.Presentation.Features
            {
                internal class Container
                {
                    internal sealed class SaveRequest;
                    public sealed class SaveResponse;
                    private sealed class SaveMapper;
                }

                [System.Runtime.CompilerServices.CompilerGenerated]
                public sealed class GeneratedRequest;
                public sealed class SaveRequestBase;
                public sealed class Saverequest;
                public interface IWidgetEndpoint;
                public readonly record struct ValueResponse(int Value);
            }

            namespace Sample.Presentation.OtherFeatures { public class OtherRequest; }
            namespace Sample.Presentation.FeaturesExtra { public class ExtraRequest; }
            namespace Sample.Presentation { public class RootRequest; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(Identifier).Order().ShouldBe(["SaveMapper", "SaveResponse"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.FeatureVisibility);
    }

    [Theory(DisplayName = "Feature visibility ignores projects outside the Presentation layer")]
    [InlineData("Sample.Application")]
    [InlineData("Sample.Presentation.Tests")]
    [InlineData("Sample.OtherPresentation")]
    public async Task FeatureVisibilityOutsidePresentation(string assemblyName)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Types.cs", """
            namespace Sample.Presentation.Features.Widgets;
            public sealed record ListRequest(int Page);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project.WithAssemblyName(assemblyName));

        diagnostics.ShouldBeEmpty();
    }
}
