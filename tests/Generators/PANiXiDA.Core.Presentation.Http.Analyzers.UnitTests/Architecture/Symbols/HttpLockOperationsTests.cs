using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpLockOperationsTests
{
    [Theory(DisplayName = "Lock entry requires a known non-null object")]
    [InlineData("Stable", true)]
    [InlineData("First", false)]
    [InlineData("Mutable", false)]
    [InlineData("Missing", false)]
    [InlineData("null!", false)]
    [InlineData("", false)]
    public async Task KnownLockOperand(string expression, bool known)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Locks.cs", $$"""
            sealed class Fixture
            {
                private static readonly object Stable = new();
                private static readonly object? First = Second;
                private static readonly object? Second = First;
                private static object Mutable = new();
                private static readonly object? Missing;

                static void Inspect()
                {
                    lock ({{expression}}) { }
                }
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var monitor = root.DescendantNodes().OfType<LockStatementSyntax>().ShouldHaveSingleItem();
        var operation = model.GetOperation(monitor.Expression, HttpWorkspace.Token);

        var enters = HttpOperations.IsKnownLockObject(operation, static operand => operand, model.Compilation, HttpWorkspace.Token);

        enters.ShouldBe(known);
    }
}
