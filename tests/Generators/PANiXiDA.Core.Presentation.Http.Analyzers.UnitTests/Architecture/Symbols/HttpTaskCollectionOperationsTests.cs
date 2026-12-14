using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpTaskCollectionOperationsTests
{
    [Fact(DisplayName = "A task collection parameter that binds to itself remains unresolved")]
    public async Task SelfBoundTaskCollection()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Tasks.cs", """
            static class Tasks
            {
                static Task Inspect(Task[] tasks) => Task.WhenAll(tasks);
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var invocation = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ShouldHaveSingleItem();
        var call = model.GetOperation(invocation, HttpWorkspace.Token).ShouldBeAssignableTo<IInvocationOperation>().ShouldNotBeNull();

        var members = HttpOperations.ObservedAggregateTaskMembers(call, model.Compilation, false,
            static (parameter, scope) => [(parameter, scope)], static (value, _) => value, HttpWorkspace.Token);

        members.ShouldBeEmpty();
    }

    [Theory(DisplayName = "An uninitialized array spread is opaque unless its length is zero")]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    [InlineData("size", 1)]
    public async Task ArraySpreadWithoutInitializer(string length, int count)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Tasks.cs", $$"""
            static class Tasks
            {
                static Task Inspect(int size) => Task.WhenAll((Task[])[.. new Task[{{length}}]]);
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var invocation = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ShouldHaveSingleItem();
        var call = model.GetOperation(invocation, HttpWorkspace.Token).ShouldBeAssignableTo<IInvocationOperation>().ShouldNotBeNull();

        var values = HttpOperations.AggregateTaskValues(HttpOperations.AggregateTaskArgument(call), HttpWorkspace.Token);

        values.OfType<ISpreadOperation>().Count().ShouldBe(count);
    }
}
