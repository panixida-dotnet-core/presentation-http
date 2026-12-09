using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.SourceGenerators.Endpoints;

namespace PANiXiDA.Core.Presentation.Http.SourceGenerators.UnitTests.Endpoints;

public sealed partial class EndpointRegistrationGeneratorTests
{
    [Fact(DisplayName = "Endpoint generator ignores projects without the HTTP runtime contract")]
    public void Generate_ShouldIgnoreMissingRuntime()
    {
        var references = References.Where(reference => !reference.Display!.EndsWith(
            "PANiXiDA.Core.Presentation.Http.dll",
            StringComparison.OrdinalIgnoreCase));
        var compilation = CSharpCompilation.Create("NoHttp", references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var driver = CSharpGeneratorDriver.Create(new EndpointRegistrationGenerator())
            .RunGenerators(compilation, TestContext.Current.CancellationToken);

        driver.GetRunResult().GeneratedTrees.ShouldBeEmpty();
        driver.GetRunResult().Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Endpoint generator compares contract symbols instead of accepting identically named foreign interfaces")]
    public void Generate_ShouldIgnoreForeignContracts()
    {
        var foreign = CSharpCompilation.Create("ForeignHttp", [CSharpSyntaxTree.ParseText("""
            namespace PANiXiDA.Core.Presentation.Http.Endpoints
            {
                public interface IEndpointGroup { }
                public interface IEndpoint<T> { }
            }
            """, cancellationToken: TestContext.Current.CancellationToken)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        foreign.Emit(stream, cancellationToken: TestContext.Current.CancellationToken).Success.ShouldBeTrue();
        var reference = MetadataReference.CreateFromImage(
            stream.ToArray(),
            new MetadataReferenceProperties(aliases: ["foreign"]));

        var (result, _) = Compile("""
            extern alias foreign;
            public class Group : foreign::PANiXiDA.Core.Presentation.Http.Endpoints.IEndpointGroup { }
            public class Endpoint : foreign::PANiXiDA.Core.Presentation.Http.Endpoints.IEndpoint<Group> { }
            """, additionalReference: reference);

        var generated = result.GeneratedTrees
            .Single()
            .GetText(TestContext.Current.CancellationToken)
            .ToString();
        generated.ShouldNotContain("new global::Group(");
        generated.ShouldNotContain("new global::Endpoint(");
    }
}
