using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Boolean comparisons bind the helper argument used to authorize a route")]
    [InlineData("true", "enabled == true", false)]
    [InlineData("false", "enabled != true", false)]
    [InlineData("true", "enabled != true", true)]
    [InlineData("false", "enabled == true", true)]
    [InlineData("false", "enabled == false", false)]
    [InlineData("true", "enabled == Enabled", true)]
    [InlineData("Enabled", "enabled == true", true)]
    [InlineData("true", "(object)enabled == (object)true", true)]
    [InlineData("true", "enabled && DateTime.UtcNow == DateTime.UnixEpoch", true)]
    public async Task AuthorizationWithBoundBooleanComparison(string argument, string condition, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Authorize(route, {{argument}});
            }

            private static bool Enabled => Environment.TickCount > 0;

            private static void Authorize(RouteHandlerBuilder route, bool enabled)
            {
                if ({{condition}}) route.RequireAuthorization();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PHTTP015"] : []);
    }

    [Theory(DisplayName = "Bound exits between registration and authorization must be reachable to bypass policy")]
    [InlineData("true", false)]
    [InlineData("false", true)]
    [InlineData("Environment.TickCount > 0", true)]
    public async Task AuthorizationBetweenBoundExits(string argument, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                if (!enabled) return;
                route.RequireAuthorization();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PHTTP015"] : []);
    }

    [Fact(DisplayName = "Calls in invalid attributes do not register routes or supply an authorization decision")]
    public async Task AttributeCallsDoNotRunWithMap()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(mapping: string.Empty);
        workspace.AddEndpoint("ListEndpoint", """
            private static EndpointMapBuilder Other => throw new NotSupportedException();
            [Marked(Other.MapGet("/attribute", TypedResults.NoContent).RequireAuthorization())]
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);
            private sealed class MarkedAttribute : Attribute { public MarkedAttribute(object value) { } }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0182")).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP015");
    }

    [Theory(DisplayName = "Control flow prevents a different statement from supplying authorization")]
    [InlineData("if (Environment.TickCount > 0) { branch.MapGet(builder.Route, TypedResults.NoContent); return; } branch.RequireAuthorization();")]
    [InlineData("var mapped = builder.MapGet(builder.Route, TypedResults.NoContent); if (Environment.TickCount > 0) goto Done; mapped.RequireAuthorization(); Done: return;")]
    [InlineData("if (Environment.TickCount > 0) goto Policy; var mapped = builder.MapGet(builder.Route, TypedResults.NoContent); Policy: branch.RequireAuthorization();")]
    [InlineData("if (Environment.TickCount > 0) goto Map; builder.Group.RequireAuthorization(); Map: builder.MapGet(builder.Route, TypedResults.NoContent);")]
    [InlineData("builder.MapGet(builder.Route, TypedResults.NoContent); if (Environment.TickCount > 0) goto Done; builder.Group.RequireAuthorization(); Done: return;")]
    [InlineData("builder.MapGet(builder.Route, TypedResults.NoContent); if (Environment.TickCount > 0) builder.Group.RequireAuthorization();")]
    public async Task NonEquivalentControlFlow(string statements)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var branch = builder.MapGroup("/branch");
                {{statements}}
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe("PHTTP015");
    }

    [Fact(DisplayName = "A later unconditional group policy applies to a route on the same group in a conditional block")]
    public async Task GroupPolicyAfterConditionalMapping()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var group = builder.MapGroup("/widgets");
                if (Environment.TickCount > 0)
                {
                    group.MapGet(builder.Route, TypedResults.NoContent);
                }

                group.RequireAuthorization();
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A branch can authorize its route on a parent group created outside the branch")]
    public async Task GroupPolicyInMappingBranch()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var group = builder.MapGroup("/widgets");
                if (Environment.TickCount > 0)
                {
                    group.RequireAuthorization();
                    group.MapGet(builder.Route, TypedResults.NoContent);
                }
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Authorization in an unconditional operand runs with its registration")]
    [InlineData(" is not null && Environment.TickCount > 0")]
    [InlineData(""".ToString() + "registered" """)]
    public async Task AuthorizationOnLeftOperand(string suffix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints);");
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                _ = builder.MapGet(builder.Route, TypedResults.NoContent).AllowAnonymous(){{suffix}};
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "An unbound control-flow region cannot prove that authorization executes")]
    public async Task UnboundRegion()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Incomplete.cs", """
            [Incomplete(() => { int first = 0; int second = 1; })]
            class Sample;
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var body = (BlockSyntax)root.DescendantNodes().OfType<LambdaExpressionSyntax>().ShouldHaveSingleItem().Body;
        var flow = model.AnalyzeControlFlow(body.Statements[0], body.Statements[1]).ShouldNotBeNull();

        flow.Succeeded.ShouldBeFalse();
        HttpRegistrations.IsContinuousRegion(flow, nested: false).ShouldBeFalse();
    }

    [Theory(DisplayName = "Authorization regions require ordinary flow between sibling statements and no alternate entry")]
    [InlineData("Console.WriteLine(1);", false, true)]
    [InlineData("return;", false, false)]
    [InlineData("if (skip) return;", false, false)]
    [InlineData("if (true) { Console.WriteLine(1); return; }", true, true)]
    [InlineData("Console.WriteLine(1); Label: Console.WriteLine(2);", true, false, "if (skip) goto Label;")]
    public async Task RegionReachability(string statements, bool nested, bool expected, string prefix = "")
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Flow.cs", $$"""
            class Sample { static void Inspect(bool skip) { {{prefix}} {{statements}} } }
            """);
        var model = (await document.GetSemanticModelAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var root = (await document.GetSyntaxRootAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var body = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ShouldHaveSingleItem().Body!;
        var start = prefix.Length == 0 ? 0 : 1;
        var flow = model.AnalyzeControlFlow(body.Statements[start], body.Statements.Last()).ShouldNotBeNull();

        HttpRegistrations.IsContinuousRegion(flow, nested).ShouldBe(expected);
    }
}
