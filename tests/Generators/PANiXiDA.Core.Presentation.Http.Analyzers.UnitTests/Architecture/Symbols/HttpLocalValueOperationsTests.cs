using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpLocalValueOperationsTests
{
    [Fact(DisplayName = "An unresolved collection cannot prove a first iteration")]
    public void MissingArrayCollection() =>
        HttpOperations.IsNonEmptyArray(null, static operation => operation).ShouldBeFalse();

    [Theory(DisplayName = "A switch local is resolved only in its own section when permitted")]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task SwitchSectionLocal(bool includeSwitchSections, bool moved, bool resolved)
    {
        using var workspace = new HttpWorkspace();
        var secondSection = moved ? "case false: value = 2; _ = value; break;" : "";
        var firstSection = moved ? "case true: var value = 1; break;" : "case true: var value = 1; _ = value; break;";
        var document = workspace.Add("Locals.cs", $$"""
            static class SwitchLocals
            {
                static void Inspect(bool enabled)
                {
                    switch (enabled)
                    {
                        {{firstSection}}
                        {{secondSection}}
                    }
                }
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var reference = root.DescendantNodes().OfType<IdentifierNameSyntax>().Last(node => node.Identifier.ValueText == "value");
        var operation = model.GetOperation(reference, HttpWorkspace.Token).ShouldBeAssignableTo<ILocalReferenceOperation>().ShouldNotBeNull();

        var initializer = HttpOperations.LocalValue(operation, HttpWorkspace.Token, includeSwitchSections: includeSwitchSections);

        initializer?.ConstantValue.Value.ShouldBe(resolved ? 1 : (object?)null);
    }
}
