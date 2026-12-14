using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpPositionalPatternOperationsTests
{
    [Theory(DisplayName = "Only an extension receiver with a known pattern input supplies an argument")]
    [InlineData("value is (0, 0)", 0, 1)]
    [InlineData("value is (0, 0)", 1, 0)]
    [InlineData("new Pair() is (0, 0)", 0, 0)]
    [InlineData("(value, true) is ((0, 0), true)", 0, 0)]
    public async Task PositionalArguments(string expression, int parameterIndex, int argumentCount)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Patterns.cs", $$"""
            static class Patterns
            {
                static bool Inspect(int value) => {{expression}};

                internal static void Deconstruct(this int value, out int first, out int second)
                {
                    first = second = value;
                }

                private sealed class Pair
                {
                    public void Deconstruct(out int first, out int second)
                    {
                        first = second = 0;
                    }
                }
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var pattern = root.DescendantNodes().OfType<RecursivePatternSyntax>()
            .Select(node => model.GetOperation(node, HttpWorkspace.Token)).OfType<IRecursivePatternOperation>()
            .Where(operation => operation.DeconstructSymbol is IMethodSymbol).ShouldHaveSingleItem();
        var method = (IMethodSymbol)pattern.DeconstructSymbol!;

        var values = HttpOperations.CallParameterValues(pattern, (method.ReducedFrom ?? method).Parameters[parameterIndex], HttpWorkspace.Token);

        values.Count().ShouldBe(argumentCount);
    }
}
