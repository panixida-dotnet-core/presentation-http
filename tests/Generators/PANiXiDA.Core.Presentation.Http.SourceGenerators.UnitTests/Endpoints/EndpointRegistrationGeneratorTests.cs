using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.SourceGenerators.Endpoints;

namespace PANiXiDA.Core.Presentation.Http.SourceGenerators.UnitTests.Endpoints;

public sealed partial class EndpointRegistrationGeneratorTests
{
    private static readonly MetadataReference[] References =
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))];

    private const string GroupBaseSource = """
        public abstract class Base : PANiXiDA.Core.Presentation.Http.Endpoints.IEndpointGroup
        {
            public string Route => "/";
            public string Name => "Group";
            public Asp.Versioning.ApiVersion ApiVersion => new(1, 0);
            public virtual void Map(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints) { }
        }
        """;

    private static (GeneratorDriverRunResult Result, Compilation Compilation) Compile(
        string source,
        string? expectedDiagnostic = null,
        MetadataReference? additionalReference = null,
        string? expectedCompilerDiagnostic = null)
    {
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create("GeneratedEndpoints_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(
                source,
                parseOptions,
                cancellationToken: TestContext.Current.CancellationToken)],
            additionalReference is null ? References : References.Append(additionalReference),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                allowUnsafe: true));
        var driver = CSharpGeneratorDriver
            .Create([new EndpointRegistrationGenerator().AsSourceGenerator()], parseOptions: parseOptions)
            .RunGeneratorsAndUpdateCompilation(
                compilation,
                out var updated,
                out var diagnostics,
                TestContext.Current.CancellationToken);
        if (expectedDiagnostic is null)
        {
            diagnostics.ShouldBeEmpty();
        }
        else
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Id.ShouldBe(expectedDiagnostic);
            diagnostic.Descriptor.Category.ShouldBe("PHttp");
            diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        }
        var compilerErrors = updated
            .GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Id);
        compilerErrors.ShouldBe(expectedCompilerDiagnostic is null ? [] : [expectedCompilerDiagnostic]);
        return (driver.GetRunResult(), updated);
    }
}
