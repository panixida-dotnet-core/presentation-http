using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Symbols;

public sealed class HttpOperationsTests
{
    [Fact(DisplayName = "A missing condition operation has no provable Boolean value")]
    public void MissingCondition()
    {
        HttpOperations.BoundBoolean(null, operation => operation).ShouldBeNull();
    }

    [Theory(DisplayName = "A local can supply a value only when its initializer is available and the value remains stable")]
    [InlineData("int value = 4; Use(value);", 4)]
    [InlineData("int value = checked(4); Use(value);", 4)]
    [InlineData("int value = 4; int other = value; Use(value);", 4)]
    [InlineData("int value = 4; int other; other = value; Use(value);", 4)]
    [InlineData("int value = 4; _ = Sample.value; Use(value);", 4)]
    [InlineData("int value; value = 4; Use(value);", null)]
    [InlineData("int value = 4; value = 9; Use(value);", null)]
    [InlineData("int value = 4; value++; Use(value);", null)]
    [InlineData("int value = 4; Change(ref value); Use(value);", null)]
    [InlineData("int value = 4; Reset(out value); Use(value);", null)]
    [InlineData("int value = 4; ref int link = ref value; Use(value);", null)]
    [InlineData("int value = 4; int other = 5; (value, other) = (1, 2); Use(value);", null)]
    [InlineData("var (value, other) = (4, 5); Use(value);", null)]
    [InlineData("for (int value = 4; value < 5; value++) { Use(value); }", null)]
    public async Task LocalInitializer(string statements, int? expected)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Sample.cs", $$"""
            static class Sample
            {
                static void Inspect() { {{statements}} }
                static int value => 0;
                static void Change(ref int value) => value++;
                static void Reset(out int value) => value = 0;
                static void Use(int value) { }
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var call = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(item => item.Expression.ToString() == "Use").ShouldHaveSingleItem();
        var local = model.GetOperation(call.ArgumentList.Arguments[0].Expression, HttpWorkspace.Token).ShouldBeAssignableTo<ILocalReferenceOperation>().ShouldNotBeNull();

        var initializer = HttpOperations.LocalValue(local, HttpWorkspace.Token);

        if (expected is null)
        {
            initializer.ShouldBeNull();
        }
        else
        {
            initializer.ShouldNotBeNull().ConstantValue.Value.ShouldBe(expected.Value);
        }
    }

    [Theory(DisplayName = "Extension receivers and named arguments are read from the invocation symbols")]
    [InlineData("target.Transfer(count: 5)")]
    [InlineData("(target).Transfer(count: (5))")]
    [InlineData("Transfers.Transfer(count: 5, value: target)")]
    public async Task ExtensionArguments(string callText)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Sample.cs", $$"""
            static class Transfers
            {
                internal static void Transfer(this string value, int count) { }
                internal static void Inspect(string target) => {{callText}};
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var expression = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ShouldHaveSingleItem();
        var invocation = model.GetOperation(expression, HttpWorkspace.Token).ShouldBeAssignableTo<IInvocationOperation>().ShouldNotBeNull();

        HttpOperations.Receiver(invocation).ShouldBeAssignableTo<IParameterReferenceOperation>().ShouldNotBeNull().Parameter.Name.ShouldBe("target");
        HttpOperations.Argument(invocation, "count").ShouldNotBeNull().Value.ConstantValue.Value.ShouldBe(5);
        HttpOperations.Argument(invocation, "missing").ShouldBeNull();
    }

    [Fact(DisplayName = "Named lookup ignores arguments without a declared parameter in a C# vararg invocation")]
    public async Task VarargArguments()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Sample.cs", """
            static class Sample
            {
                static void Collect(int count, __arglist) { }
                static void Inspect() => Collect(5, __arglist("value"));
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var syntax = root.DescendantNodes().OfType<InvocationExpressionSyntax>().First();
        var invocation = model.GetOperation(syntax, HttpWorkspace.Token).ShouldBeAssignableTo<IInvocationOperation>().ShouldNotBeNull();

        HttpOperations.Argument(invocation, "extra").ShouldBeNull();
        HttpOperations.Argument(invocation, "count").ShouldNotBeNull().Value.ConstantValue.Value.ShouldBe(5);
    }

    [Fact(DisplayName = "A detached flow operation cannot prove that a parameter remains unmodified")]
    public async Task DetachedParameterReference()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Sample.cs", """
            static class Sample { static void Inspect(int value) => Console.WriteLine(value); }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var declaration = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ShouldHaveSingleItem();
        var graph = ControlFlowGraph.Create(declaration, model, HttpWorkspace.Token).ShouldNotBeNull();
        var parameter = graph.Blocks.SelectMany(block => block.Operations)
            .SelectMany(operation => operation.Descendants()).OfType<IParameterReferenceOperation>().ShouldHaveSingleItem();

        HttpOperations.IsUnmodified(parameter, HttpWorkspace.Token).ShouldBeFalse();
    }

    [Theory(DisplayName = "Only built-in delegate combinations and removals supply an invocation list")]
    [InlineData("1 + 2")]
    [InlineData("1 - 2")]
    [InlineData("1 * 2")]
    [InlineData("Delegate.CreateDelegate(typeof(Action), typeof(Sample), nameof(Empty))")]
    [InlineData("Delegate.Combine(Values())")]
    [InlineData("Delegate.Combine((Delegate?[])(object)\"invalid\")")]
    public async Task NonComposedDelegateExpressions(string expression)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Sample.cs", $$"""
            static class Sample
            {
                static object? Inspect() => {{expression}};
                static Delegate?[] Values() => [];
                static void Empty() { }
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var inspect = root.DescendantNodes().OfType<MethodDeclarationSyntax>().First();
        var value = model.GetOperation(inspect.ExpressionBody!.Expression, HttpWorkspace.Token).ShouldNotBeNull();

        HttpOperations.CombinedDelegateOperands(value, 0, (operand, scope) => (operand, scope), HttpWorkspace.Token).ShouldBeNull();
    }

    [Theory(DisplayName = "Delegate removal compares known lambdas and method groups without assuming opaque targets match")]
    [InlineData("Lambda", "Lambda", 0)]
    [InlineData("Lambda", "OtherLambda", 1)]
    [InlineData("Lambda", "Static", 1)]
    [InlineData("Lambda", "Unknown()", null)]
    [InlineData("Static", "Lambda", 1)]
    [InlineData("Static", "Static", 0)]
    [InlineData("Static", "OtherStatic", 1)]
    [InlineData("Static", "Instance", null)]
    [InlineData("Static", "Unknown()", null)]
    [InlineData("Instance", "Static", null)]
    [InlineData("boundInstance", "boundInstance", 0)]
    [InlineData("boundInstance", "OtherInstance", null)]
    [InlineData("Unknown()", "Lambda", null)]
    [InlineData("Unknown()", "Unknown()", null)]
    [InlineData("Lambda", "Lambda", null, true)]
    public async Task RemoveDelegateTargets(string source, string removal, int? remaining, bool differentScope = false)
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Sample.cs", $$"""
            sealed class Sample
            {
                Delegate? Inspect()
                {
                    Action Lambda = () => { };
                    Action OtherLambda = () => { };
                    Action boundInstance = Instance;
                    Action source = {{source}};
                    Action removal = {{removal}};
                    return Delegate.Remove(source, removal);
                }

                static void Static() { }
                static void OtherStatic() { }
                void Instance() { }
                void OtherInstance() { }
                extern Action Unknown();
            }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token))!;
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token))!;
        var expression = root.DescendantNodes().OfType<ReturnStatementSyntax>().ShouldHaveSingleItem();
        var value = model.GetOperation(expression.Expression!, HttpWorkspace.Token).ShouldNotBeNull();

        var operands = HttpOperations.CombinedDelegateOperands(value, 0, (operand, scope) =>
        {
            var resolved = HttpOperations.ResolveLocalValue(operand, HttpWorkspace.Token) ?? operand;
            var declaration = differentScope && operand.Syntax.ToString() == "removal" ? 1 : scope;
            return (resolved, declaration);
        }, HttpWorkspace.Token);

        (operands?.Length).ShouldBe(remaining);
    }
}
