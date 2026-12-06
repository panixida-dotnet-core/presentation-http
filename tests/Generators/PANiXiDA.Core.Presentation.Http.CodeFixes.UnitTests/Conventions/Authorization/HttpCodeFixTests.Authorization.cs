using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;

using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Fix All removes only duplicate authorization and converges")]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task RedundantAuthorizationFixAll(FixAllScope scope)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).RequireAuthorization().RequireAuthorization();
                var existing = builder.MapPost(builder.Route, Handle);
                existing.RequireAuthorization();
                existing.AllowAnonymous();
            }
            private static NoContent Handle() => TypedResults.NoContent();
            """, modifiers: "internal");
        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);
        var authorization = diagnostics.Where(diagnostic => diagnostic.Id == "PANHTTP016").ToArray();
        authorization.Length.ShouldBe(3);
        var sealing = diagnostics.Where(diagnostic => diagnostic.Id == "PANHTTP007").ShouldHaveSingleItem();

        var single = (await HttpWorkspace.ActionsAsync(endpoint, authorization[0])).ShouldHaveSingleItem();
        var other = (await HttpWorkspace.ActionsAsync(endpoint, sealing)).ShouldHaveSingleItem();
        string[] ids = ["PANHTTP007", "PANHTTP016"];
        var action = await HttpWorkspace.FixAllAsync(endpoint, ids, single.EquivalenceKey!, scope);
        var unkeyed = await HttpWorkspace.FixAllAsync(endpoint, ["PANHTTP016"], null, scope);
        var scoped = await HttpWorkspace.FixAllAsync(endpoint, ["PANHTTP016"], other.EquivalenceKey, scope);
        var solution = await HttpWorkspace.ApplyAsync(action!);

        (await HttpWorkspace.FixAllAsync(endpoint, ids, null, scope)).ShouldBeNull();
        single.EquivalenceKey.ShouldNotBe(other.EquivalenceKey);
        var text = await TextAsync(solution, endpoint);
        (await TextAsync(await HttpWorkspace.ApplyAsync(unkeyed.ShouldNotBeNull()), endpoint)).ShouldBe(text);
        (await TextAsync(await HttpWorkspace.ApplyAsync(scoped.ShouldNotBeNull()), endpoint)).ShouldBe(text);
        text.ShouldNotContain("RequireAuthorization");
        text.ShouldContain("existing.AllowAnonymous();");
        var fixedEndpoint = solution.GetDocument(endpoint.Id)!;
        (await HttpWorkspace.AnalyzeAsync(fixedEndpoint.Project)).ShouldHaveSingleItem().Id.ShouldBe("PANHTTP007");
        (await HttpWorkspace.FixAllAsync(fixedEndpoint, ids, single.EquivalenceKey!, scope)).ShouldBeNull();
    }

    [Theory(DisplayName = "Removing redundant authorization preserves trivia inside the declaration")]
    [InlineData("", true)]
    [InlineData("/* policy */", false)]
    public async Task RedundantAuthorizationWithTrivia(string trivia, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent)
                .RequireAuthorization({{trivia}});
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PANHTTP016");
        var actions = await HttpWorkspace.ActionsAsync(endpoint, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldNotContain("RequireAuthorization");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Authorization compares known attributes and leaves policy expressions to the author")]
    [InlineData("""[new Microsoft.AspNetCore.Authorization.AuthorizeAttribute("work") { Roles = "Editor" }]""", true)]
    [InlineData("""new Microsoft.AspNetCore.Authorization.AuthorizeAttribute("work") { Roles = Environment.MachineName }""", false)]
    [InlineData("new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(\"work\") { Roles = \"Editor\" }", true)]
    [InlineData("new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(\"work\") { Roles = \"Publisher\" }", false)]
    [InlineData("new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(Environment.MachineName)", false)]
    public async Task AuthorizationAttributePolicies(string policy, bool duplicates)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup("""
            EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints)
                .RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute("work") { Roles = "Editor" });
            """);
        var document = workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent)
                .RequireAuthorization({{policy}});
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        if (duplicates)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Id.ShouldBe("PANHTTP016");
            (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }
}
