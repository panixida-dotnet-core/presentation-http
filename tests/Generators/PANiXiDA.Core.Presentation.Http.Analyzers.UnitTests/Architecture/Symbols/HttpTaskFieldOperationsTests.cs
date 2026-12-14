using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpTaskFieldOperationsTests
{
    [Fact(DisplayName = "Readonly field initializers are resolved only from the analyzed compilation")]
    public async Task ReadonlyFieldSource()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("FieldSource.cs", """
            static class Fixture
            {
                private static readonly Task Value = Task.CompletedTask;

                static Task Read() => Value;
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var expression = root.DescendantNodes().OfType<ArrowExpressionClauseSyntax>().ShouldHaveSingleItem().Expression;
        var field = model.GetOperation(expression, HttpWorkspace.Token).ShouldBeAssignableTo<IFieldReferenceOperation>().ShouldNotBeNull();

        var fromSource = HttpOperations.ObservedTaskField(field, model.Compilation, default, HttpWorkspace.Token);
        var withoutSource = HttpOperations.ObservedTaskField(field, model.Compilation.RemoveSyntaxTrees(model.SyntaxTree), default, HttpWorkspace.Token);

        fromSource.ShouldNotBeNull();
        withoutSource.ShouldBeNull();
    }

    [Fact(DisplayName = "A readonly field without a source declaration remains unresolved")]
    public async Task ReadonlyMetadataField()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("FieldSource.cs", """
            static class Fixture
            {
                static TimeSpan Read() => TimeSpan.Zero;
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var expression = root.DescendantNodes().OfType<ArrowExpressionClauseSyntax>().ShouldHaveSingleItem().Expression;
        var field = model.GetOperation(expression, HttpWorkspace.Token).ShouldBeAssignableTo<IFieldReferenceOperation>().ShouldNotBeNull();

        var source = HttpOperations.ObservedTaskField(field, model.Compilation, default, HttpWorkspace.Token);

        source.ShouldBeNull();
    }
}
