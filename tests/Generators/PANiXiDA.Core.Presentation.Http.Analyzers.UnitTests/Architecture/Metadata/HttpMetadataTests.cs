using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Metadata;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Metadata;

public sealed class HttpMetadataTests
{
    [Theory(DisplayName = "Known metadata retains both its constant value and its original source location")]
    [InlineData("""public string Name => "Endpoint";""", "Endpoint", true)]
    [InlineData("""public string Name { get => "Endpoint"; }""", "Endpoint", true)]
    [InlineData("""public string Name { get { return "Endpoint"; } }""", "Endpoint", true)]
    [InlineData("""public string Name { get; } = "Endpoint";""", "Endpoint", true)]
    [InlineData("""public string Name => null!;""", null, true)]
    [InlineData("""public string Name => string.Concat("End", "point");""", null, false)]
    [InlineData("""public string Name { get; }""", null, false)]
    [InlineData("""public string Name { get; init; } = "Endpoint";""", null, false)]
    [InlineData("""public int Name => 1;""", null, false)]
    [InlineData("""public string Name { get { throw new System.NotImplementedException(); } }""", null, false)]
    [InlineData("""public string Name { set { } }""", null, false)]
    [InlineData("""public string Name { get; } = "Endpoint"; public Sample() => Name = "Other";""", null, false)]
    [InlineData("""public string Name { get { var value = "Endpoint"; return value; } }""", null, false)]
    public async Task ConstantMetadata(string declaration, string? expected, bool known)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Sample.cs", $$"""sealed class Sample { {{declaration}} }""");
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var property = compilation.GetTypeByMetadataName("Sample")!.GetMembers("Name").OfType<IPropertySymbol>().ShouldHaveSingleItem();

        var metadata = HttpMetadata.ConstantString(compilation, property, HttpWorkspace.Token);

        metadata.HasValue.ShouldBe(known);
        metadata?.Value.ShouldBe(expected);
        if (known)
        {
            metadata!.Value.Location.SourceTree.ShouldBe(await document.GetSyntaxTreeAsync(HttpWorkspace.Token));
        }
    }

    [Fact(DisplayName = "Metadata from an external property or a synthesized record property has no source expression")]
    public async Task PropertiesWithoutSourceExpressions()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Sample.cs", "record Sample(string Name);");
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var external = compilation.GetSpecialType(SpecialType.System_String).GetMembers("Length").OfType<IPropertySymbol>().ShouldHaveSingleItem();
        var synthesized = compilation.GetTypeByMetadataName("Sample")!.GetMembers("Name").OfType<IPropertySymbol>().ShouldHaveSingleItem();

        HttpMetadata.SourceExpression(null, HttpWorkspace.Token).ShouldBeNull();
        HttpMetadata.SourceExpression(external, HttpWorkspace.Token).ShouldBeNull();
        HttpMetadata.SourceExpression(synthesized, HttpWorkspace.Token).ShouldBeNull();
    }
}
