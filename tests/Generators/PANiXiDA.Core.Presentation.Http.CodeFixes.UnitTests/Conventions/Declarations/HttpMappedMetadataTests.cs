using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Conventions.Declarations;

public sealed class HttpMappedMetadataTests
{
    [Theory(DisplayName = "Only immutable route metadata from the mapped method's own builder supplies a stable value")]
    [InlineData("_ = builder.Route;", "builder.Route", true)]
    [InlineData("_ = builder.Group;", "builder.Group", false)]
    [InlineData("Action<EndpointMapBuilder> configure = alias => { _ = alias.Route; };", "alias.Route", false)]
    public async Task StableBuilderProperties(string body, string access, bool stable)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Mapping.cs", $$"""
            internal static class Configurations
            {
                internal static void Map(EndpointMapBuilder builder) { {{body}} }
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ShouldHaveSingleItem();
        var member = method.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Single(node => node.ToString() == access);
        var mapBuilder = model.Compilation.GetTypeByMetadataName("PANiXiDA.Core.Presentation.Http.Endpoints.EndpointMapBuilder");
        var operation = model.GetOperation(member, HttpWorkspace.Token).ShouldNotBeNull();

        HttpEdits.IsStableMappedValue(operation, model.GetDeclaredSymbol(method, HttpWorkspace.Token)!, mapBuilder, HttpWorkspace.Token).ShouldBe(stable);
    }
}
