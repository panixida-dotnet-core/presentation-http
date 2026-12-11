using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    [Theory(DisplayName = "Mapper names use CLR arity and the ordinal Mapper suffix on authored and generated types")]
    [InlineData(SourceExtension, false)]
    [InlineData(GeneratedExtension, false)]
    [InlineData(SourceExtension, true)]
    public async Task MapperNames(string extension, bool useGenerator)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("MapperAttribute.cs", """
            namespace Riok.Mapperly.Abstractions;
            internal sealed class MapperAttribute : System.Attribute;
            """);
        var compilation = await CompileAsync(workspace, useGenerator, (WidgetsScenario + extension, """
            using Riok.Mapperly.Abstractions;

            namespace Sample.Presentation.Features.Widgets.Read.List;

            [Mapper] internal static class ListMapper;
            [Mapper] internal abstract class Abstractmapping;
            [Mapper] internal sealed class GenericMapper<T>;
            [Mapper] internal sealed class Lowercasemapper;
            [Mapper] internal sealed partial class PartialMapping;
            internal sealed partial class PartialMapping;
            internal static class Unmarked;

            internal sealed class Outer<T>
            {
                [Mapper] internal static class NestedMapper;
                [Mapper] internal static class Nested;
                [Mapper] internal sealed class NestedMapper<TItem>;
            }
            """));
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);
        var mappers = diagnostics.Where(diagnostic => diagnostic.Id == HttpDiagnosticIds.MapperSuffix).ToArray();

        mappers.Select(Identifier).Order().ShouldBe(["Abstractmapping", "GenericMapper", "Lowercasemapper", "Nested", "NestedMapper", "PartialMapping"]);
        mappers.Where(diagnostic => diagnostic.GetMessage().Contains('`')).ShouldAllBe(diagnostic =>
            !diagnostic.Properties.ContainsKey(HttpDiagnosticProperties.Target));
    }
}
