using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpSpreadOperationsTests
{
    [Theory(DisplayName = "Spread analysis resolves enumerators only in a supported binding context")]
    [InlineData("internal int[] Value { get; } = [.. new Values()];", true)]
    [InlineData("""
        internal int[] Value { get; } = [.. ((Func<Values>)(() =>
        {
            foreach (var item in Array.Empty<int>()) { }
            return new Values();
        }))()];
        """, true)]
    [InlineData("[Example([.. new Values()])] internal static void Use() { }", false)]
    [InlineData("internal static void Use<T>(T input) where T : System.Collections.IEnumerable { object[] result = [.. input]; }", true)]
    [InlineData("internal static void Use(Input input) { int[] result = [.. input]; }", true)]
    public async Task SpreadBindingContext(string declaration, bool resolves)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Spread.cs", $$"""
            sealed class Fixture
            {
                {{declaration}}

                private sealed class ExampleAttribute(int[] values) : Attribute;

                internal interface Input : System.Collections.Generic.IEnumerable<int>;

                private struct Values
                {
                    public int Current => 0;
                    public bool MoveNext() => false;
                    public Values GetEnumerator() => this;
                }
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var syntax = root.DescendantNodes().OfType<SpreadElementSyntax>().ShouldHaveSingleItem();
        var spread = model.GetOperation(syntax, HttpWorkspace.Token).ShouldBeAssignableTo<ISpreadOperation>().ShouldNotBeNull();

        var calls = HttpOperations.BoundCalls(spread, model.Compilation, static operation => operation)
            .Where(call => call.Operation == spread);

        calls.Any().ShouldBe(resolves);
    }
}
