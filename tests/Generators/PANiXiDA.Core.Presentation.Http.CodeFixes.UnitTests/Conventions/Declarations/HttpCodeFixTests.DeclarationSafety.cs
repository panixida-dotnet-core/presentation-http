using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    private const string SealedDiagnostic = "PHTTP007";
    private const string GroupPropertyDiagnostic = "PHTTP004";

    [Theory(DisplayName = "Declaration fixes leave generated source and generic endpoint arity to the author")]
    [InlineData("List.g.cs", "List", true)]
    [InlineData("ListEndpoint.cs", "ListEndpoint<T>", false)]
    public async Task GeneratedAndGenericDeclarationsHaveNoFix(string file, string declaration, bool generated)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var modifiers = generated ? "internal" : "internal sealed";
        var endpoint = workspace.Add("Features/Widgets/Read/List/" + file, $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;

            {{modifiers}} class {{declaration}} : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "List";
                public string Route => "/";
                public string Summary => "List widgets";
                {{SimpleMap}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(generated
            ? [EndpointSuffixDiagnostic, SealedDiagnostic] : [EndpointSuffixDiagnostic]);
        foreach (var diagnostic in diagnostics)
        {
            (await HttpWorkspace.ActionsAsync(endpoint, diagnostic)).ShouldBeEmpty();
        }
    }

    [Theory(DisplayName = "Sealing is withheld for already sealed and abstract types and for protected or virtual members")]
    [InlineData("internal sealed", "")]
    [InlineData("internal abstract", "")]
    [InlineData("internal", "protected string ProtectedName => Name;")]
    [InlineData("internal", "internal virtual string VirtualName => Name;")]
    public async Task SealRejectsIneligibleDeclarations(string modifiers, string member)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(EndpointClass, SimpleMap + "\n" + member, modifiers: modifiers);
        var diagnostic = await DiagnosticOnAsync(endpoint, SealedDiagnostic, EndpointClass);

        (await HttpWorkspace.ActionsAsync(endpoint, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A seal action follows the modifier order for partial types")]
    public async Task SealPrecedesPartialModifier()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(EndpointClass, SimpleMap, modifiers: "internal partial");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        var fixedSolution = await ApplyAsync(endpoint, diagnostic);

        (await TextAsync(fixedSolution, endpoint)).ShouldContain("internal sealed partial class ListEndpoint");
        (await HttpWorkspace.AnalyzeAsync(fixedSolution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Sealing an internal endpoint preserves overrides inherited from its base class")]
    public async Task SealPreservesOverride()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", $$"""
            using Sample.Presentation.Features.Widgets;
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal abstract class BaseEndpoint { public abstract int Describe(); }
            internal class ListEndpoint : BaseEndpoint, IEndpoint<WidgetsEndpoints>
            {
                public string Name => "List";
                public string Route => "/";
                public string Summary => "List widgets";
                public override int Describe() => 1;
                {{SimpleMap}}
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        var solution = await ApplyAsync(endpoint, diagnostic);

        (await TextAsync(solution, endpoint)).ShouldContain("public override int Describe() => 1;");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A stale seal diagnostic on a using directive has no code action")]
    public async Task SealDeclinesStaleDiagnosticOutsideType()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Using.cs", "using System.Text;");
        var diagnostic = await DiagnosticOnAsync(document, SealedDiagnostic, "System.Text");

        (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A stale get-only diagnostic cannot change a declaration without a removable setter")]
    [InlineData("public string Name => \"Widgets\";", "Name")]
    [InlineData("public string Name { get; } = \"Widgets\";", "Name")]
    [InlineData("public virtual string Name { get; private set; } = \"Widgets\";", "Name")]
    [InlineData("public override string Name { get; private set; } = \"Widgets\";", "Name")]
    [InlineData("public string Name { private set { } }", "Name")]
    [InlineData("public required string Name { get; private set; }", "Name")]
    [InlineData("public string Name { get; private set { _ = value; } }", "Name")]
    [InlineData("public string Name { get; private /* retain */ set; } = \"Widgets\";", "Name")]
    [InlineData("public string Name { get; } = \"Widgets\";", "class WidgetsEndpoints")]
    public async Task GetterDeclinesStaleDiagnostics(string property, string marker)
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.AddGroup(metadata: property);
        var diagnostic = await DiagnosticOnAsync(group, GroupPropertyDiagnostic, marker);

        (await HttpWorkspace.ActionsAsync(group, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Making group metadata get-only preserves writes and leaves existing read expressions intact")]
    [InlineData("Name = string.Empty;", false)]
    [InlineData("Name += string.Empty;", false)]
    [InlineData("_ = Name!;", false)]
    [InlineData("var other = string.Empty; other = Name;", true)]
    [InlineData("_ = Name.Length;", true)]
    public async Task GetterRetainsReferencedMetadata(string use, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.AddGroup(metadata: $$"""
            public string Name { get; private set; } = "Widgets";
            private void UseName() { {{use}} }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(GroupPropertyDiagnostic);

        var actions = await HttpWorkspace.ActionsAsync(group, diagnostic);

        if (canFix)
        {
            var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            var text = await TextAsync(solution, group);
            text.ShouldContain(use);
            text.ShouldNotContain("private set");
            (await HttpWorkspace.AnalyzeAsync(solution.GetProject(group.Project.Id)!)).ShouldBeEmpty();
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }
}
