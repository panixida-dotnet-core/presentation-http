using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpSymbolsTests
{
    [Fact(DisplayName = "Symbol lookup tolerates a compilation that does not reference HTTP or API versioning")]
    public void MissingFrameworkReferences()
    {
        var compilation = CSharpCompilation.Create("Empty");
        var symbols = new HttpSymbols(compilation);

        symbols.Endpoint.ShouldBeNull();
        symbols.GenericEndpoint.ShouldBeNull();
        symbols.Group.ShouldBeNull();
        symbols.VersioningExtensions.ShouldBeNull();
        symbols.PageParameters.ShouldBeNull();
        symbols.PageResult.ShouldBeNull();
        HttpSymbols.Same(null, null).ShouldBeFalse();
    }

    [Theory(DisplayName = "Concrete HTTP types have a constructible class or value type shape")]
    [InlineData("class Sample;", true)]
    [InlineData("abstract class Sample;", false)]
    [InlineData("struct Sample;", true)]
    [InlineData("ref struct Sample;", false)]
    [InlineData("interface Sample;", false)]
    [InlineData("enum Sample { None }", false)]
    public async Task ConcreteTypeShape(string source, bool isConcrete)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Sample.cs", source);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var type = compilation.GetTypeByMetadataName("Sample").ShouldNotBeNull();

        HttpSymbols.IsConcrete(type).ShouldBe(isConcrete);
    }

    [Fact(DisplayName = "Contract lookup distinguishes missing contracts, missing members and missing implementations")]
    public async Task MissingContractMembers()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Contracts.cs", """
            interface IContract { string Name { get; } void Map(); }
            interface IOther { string Summary { get; } }
            sealed class Implementation : IContract
            {
                string IContract.Name => "Endpoint";
                void IContract.Map() { }
            }
            """);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var type = compilation.GetTypeByMetadataName("Implementation").ShouldNotBeNull();
        var contract = compilation.GetTypeByMetadataName("IContract").ShouldNotBeNull();
        var other = compilation.GetTypeByMetadataName("IOther").ShouldNotBeNull();

        HttpSymbols.ContractProperty(type, null, "Name").ShouldBeNull();
        HttpSymbols.ContractProperty(type, other, "Name").ShouldBeNull();
        HttpSymbols.ContractProperty(type, other, "Summary").ShouldBeNull();
        HttpSymbols.ContractProperty(type, contract, "Name").ShouldNotBeNull();
        HttpSymbols.ContractMap(type, null).ShouldBeNull();
        HttpSymbols.ContractMap(type, other).ShouldBeNull();
        HttpSymbols.ContractMap(type, contract).ShouldNotBeNull();
        var registrations = new HttpRegistrations(new HttpSymbols(compilation), HttpWorkspace.Token);
        registrations.ForEndpoint(type).ShouldBeEmpty();
        registrations.GroupAuthorization(type).ShouldBeEmpty();
        HttpSymbols.Same(type, null).ShouldBeFalse();
    }
}
