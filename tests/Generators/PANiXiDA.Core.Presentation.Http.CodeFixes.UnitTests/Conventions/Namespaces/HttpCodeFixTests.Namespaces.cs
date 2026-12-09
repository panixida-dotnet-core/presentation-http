using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "A namespace-only mismatch preserves qualified and imported references")]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "global::")]
    public async Task NamespaceFix(bool namespaceStillUsed, string usingPrefix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", $$"""
            using Sample.Presentation.Features.Widgets;
            namespace Sample.Presentation.Legacy;
            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                internal static string ContractName => "List";
                public string Name => "List";
                public string Route => "/";
                public string Summary => "List widgets";
                {{SimpleMap}}
            }
            """);
        if (namespaceStillUsed)
        {
            workspace.Add("LegacyMarker.cs", """
                namespace Sample.Presentation.Legacy;
                internal sealed class LegacyMarker;
                """);
        }

        var markerReference = namespaceStillUsed ? "internal static LegacyMarker Other => new();" : string.Empty;
        var consumer = workspace.Add("Uses.cs", $$"""
            using {{usingPrefix}}Sample.Presentation.Legacy;
            using Alias = Sample.Presentation.Legacy.ListEndpoint;
            using static Sample.Presentation.Legacy.ListEndpoint;
            internal static class Uses
            {
                internal static string Name => new ListEndpoint().Name;
                internal static string Route => new Sample.Presentation.Legacy.ListEndpoint().Route;
                internal static string StaticName => Sample.Presentation.Legacy.ListEndpoint.ContractName;
                internal static string AliasedName => new Alias().Name;
                internal static string ImportedName => ContractName;
                {{markerReference}}
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PANHTTP005");

        var solution = await ApplyAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        (await TextAsync(solution, endpoint)).ShouldContain("namespace Sample.Presentation.Features.Widgets.Read.List;");
        var consumerText = await TextAsync(solution, consumer);
        consumerText.Contains($"using {usingPrefix}Sample.Presentation.Legacy;", StringComparison.Ordinal).ShouldBe(namespaceStillUsed);
        consumerText.ShouldNotContain("Sample.Presentation.Legacy.ListEndpoint");
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(endpoint.Project.Id)!)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A namespace fix avoids collisions and declarations shared with other types")]
    [InlineData("collision")]
    [InlineData("sibling")]
    [InlineData("partial")]
    [InlineData("generated-part")]
    public async Task NamespaceFixRequiresOneIndependentDeclaration(string obstruction)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var sibling = obstruction == "sibling" ? "internal sealed class Unrelated;" : string.Empty;
        var endpoint = workspace.Add("Features/Widgets/Read/List/ListEndpoint.cs", $$"""
            using Sample.Presentation.Features.Widgets;
            namespace Sample.Presentation.Legacy;

            internal sealed partial class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Name => "List";
                public string Route => "/";
                public string Summary => "List widgets";
                {{SimpleMap}}
            }

            {{sibling}}
            """);
        if (obstruction == "collision")
        {
            workspace.Add("Features/Widgets/Read/List/Existing.cs", """
                namespace Sample.Presentation.Features.Widgets.Read.List;
                internal sealed class ListEndpoint;
                """);
        }
        else if (obstruction is "partial" or "generated-part")
        {
            var name = obstruction == "generated-part" ? "Part.g.cs" : "Part.cs";
            workspace.Add("Features/Widgets/Read/List/" + name, """
                namespace Sample.Presentation.Legacy;
                internal sealed partial class ListEndpoint;
                """);
        }

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP005");
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A misplaced endpoint needs a file move before its namespace can be fixed")]
    public async Task FolderFixRequiresMatchingPhysicalLocation()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint("ListEndpoint", SimpleMap, side: "Common");
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PANHTTP005");
        (await HttpWorkspace.ActionsAsync(endpoint, diagnostic)).ShouldBeEmpty();
    }
}
