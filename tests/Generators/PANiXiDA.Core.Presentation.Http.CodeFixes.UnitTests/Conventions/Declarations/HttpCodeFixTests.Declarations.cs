using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "The endpoint declaration fix updates references and is stable on a second pass")]
    [InlineData("PHTTP006", "internal sealed", "List", "internal sealed class ListEndpoint")]
    [InlineData("PHTTP007", "internal", "ListEndpoint", "internal sealed class ListEndpoint")]
    public async Task DeclarationFix(string id, string modifiers, string name, string expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(name, SimpleMap, modifiers: modifiers);
        var reference = workspace.Add("Uses.cs", $$"""
            using Sample.Presentation.Features.Widgets.Read.List;
            internal static class Uses
            {
                internal static string Name => new {{name}}().Name;
                internal static string ReadName() => Display(new {{name}}());
                private static string Display(IEndpoint endpoint) => endpoint.Name;
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(id);
        var fixedSolution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        (await TextAsync(fixedSolution, endpoint)).ShouldContain(expected);
        (await TextAsync(fixedSolution, reference)).ShouldContain("new ListEndpoint().Name");
        (await TextAsync(fixedSolution, endpoint)).ShouldContain("""public string Name => "List";""");
        (await HttpWorkspace.AnalyzeAsync(fixedSolution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A type rename is withheld when the type name contributes to route metadata")]
    [InlineData("nameof(List)")]
    [InlineData("\"/\" + typeof(List).Name.ToLowerInvariant()")]
    [InlineData("\"/\" + GetType().Name.ToLowerInvariant()")]
    public async Task TypeNamePreservesContract(string route)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("List", SimpleMap, metadata: $"public string Route => {route};");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).Single(item => item.Id == "PHTTP006");

        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Renaming an endpoint preserves external references to its CLR name")]
    [InlineData("typeof(List).FullName!")]
    [InlineData("nameof(List)")]
    public async Task TypeRenameRetainsClrNameReferences(string name)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("List", SimpleMap);
        workspace.Add("Uses.cs", $$"""
            using Sample.Presentation.Features.Widgets.Read.List;
            internal static class Uses { internal static string Name => {{name}}; }
            """);
        var current = workspace.Project.GetDocument(endpoint.Id)!;
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(current.Project)).ShouldHaveSingleItem();

        (await HttpWorkspace.ActionsAsync(current, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A Mapperly type gains the Mapper suffix and its C# references are updated")]
    public async Task MapperRenameKeepsReferences()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("MapperAttribute.cs", """
            namespace Riok.Mapperly.Abstractions;
            internal sealed class MapperAttribute : Attribute;
            """);
        var mapper = workspace.Add("Features/Widgets/Read/List/ConvertSlice.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            [Riok.Mapperly.Abstractions.Mapper]
            internal static class ConvertSlice { internal static int Read() => 1; }
            """);
        var consumer = workspace.Add("Read.cs", """
            using Sample.Presentation.Features.Widgets.Read.List;
            internal static class Reader { internal static int Read() => ConvertSlice.Read(); }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PHTTP008");

        var solution = await ApplyAsync(workspace.Project.GetDocument(mapper.Id)!, diagnostic);

        (await TextAsync(solution, consumer)).ShouldContain("ConvertSliceMapper.Read()");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(mapper.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Only unreferenced private metadata setters can be removed")]
    public async Task GetOnlyFix()
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.AddGroup(metadata: """public string Name { get; private set; } = "Widgets";""");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).Single(item => item.Id == "PHTTP004");

        var solution = await ApplyAsync(group, diagnostic);

        (await TextAsync(solution, group)).ShouldContain("""public string Name { get; } = "Widgets";""");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(group.Project.Id)!)).ShouldBeEmpty();

        using var writable = new HttpWorkspace();
        var writableGroup = writable.AddGroup(metadata: """public string Name { get; set; } = "Widgets";""");
        var violation = (await HttpWorkspace.AnalyzeAsync(writable.Project)).Single(diagnostic => diagnostic.Id == "PHTTP004");
        (await HttpWorkspace.ActionsAsync(writableGroup, violation)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "The get-only fix preserves explicit assignments to group metadata")]
    public async Task GetOnlyFixPreservesWrites()
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.AddGroup(metadata: """
            public string Name { get; private init; } = "Widgets";
            public WidgetsEndpoints() => Name = "Widgets";
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).Single(diagnostic => diagnostic.Id == "PHTTP004");

        diagnostic.Id.ShouldBe("PHTTP004");
        (await HttpWorkspace.ActionsAsync(group, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Renaming a group preserves its metadata and updates its registrations")]
    public async Task RenameGroupKeepsReferences()
    {
        using var workspace = new HttpWorkspace();
        var group = workspace.Add("Features/Widgets/WidgetGroup.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal sealed class WidgetGroup : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) =>
                    EndpointMapper.MapGroupEndpoints<WidgetGroup>(endpoints).RequireAuthorization();
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP002");
        var solution = await ApplyAsync(group, diagnostic);

        (await TextAsync(solution, group)).ShouldContain("MapGroupEndpoints<WidgetsEndpoints>");
        (await TextAsync(solution, group)).ShouldContain("Name => \"Widgets\";");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(group.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Renaming a group requires statically preserved API version metadata")]
    [InlineData("new(1, 0)", true)]
    [InlineData("new(Environment.TickCount, 0)", false)]
    [InlineData("ApiVersion.Default", false)]
    public async Task GroupRenamePreservesVersion(string version, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        var endpoint = workspace.Add("Features/Widgets/WidgetGroup.cs", $$"""
            namespace Sample.Presentation.Features.Widgets;

            internal sealed class WidgetGroup : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => {{version}};
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PHTTP002");

        var actions = await HttpWorkspace.ActionsAsync(endpoint, diagnostic);

        if (!canFix)
        {
            actions.ShouldBeEmpty();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
        (await TextAsync(solution, endpoint)).ShouldContain($"ApiVersion => {version}");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Visibility and inheritance prevent unsafe sealing")]
    [InlineData("public", false, false)]
    [InlineData("internal", true, false)]
    [InlineData("internal", false, true)]
    public async Task SealRequiresSafeAccessibility(string accessibility, bool addDerivedType, bool exposeToFriend)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(accessibility: accessibility);
        var endpoint = workspace.AddEndpoint("ListEndpoint", SimpleMap, modifiers: accessibility);
        if (addDerivedType)
        {
            workspace.Add("Derived.cs", """
                using Sample.Presentation.Features.Widgets.Read.List;
                internal abstract class Derived : ListEndpoint;
                """);
        }

        if (exposeToFriend)
        {
            workspace.Add("AssemblyInfo.cs", """
                [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("External.Consumer")]
                """);
        }

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(item => item.Id).Order().ShouldBe(accessibility == "public" ? ["PHTTP007", "PHTTP018"] : ["PHTTP007"]);
        var diagnostic = diagnostics.Single(item => item.Id == "PHTTP007");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }
}
