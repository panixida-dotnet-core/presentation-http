using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    private const string FriendAssembly = "Other.Presentation";

    [Theory(DisplayName = "Sealing can check an internal type visible only to an assembly loaded in the same solution")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SealWhenFriendIsKnown(bool addFriend)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("AssemblyInfo.cs", $$"""
            [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("{{FriendAssembly}}")]
            """);
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(EndpointClass, SimpleMap, modifiers: "internal");
        var solution = workspace.Project.Solution;
        if (addFriend)
        {
            solution = solution.AddProject(FriendAssembly, FriendAssembly, LanguageNames.CSharp).Solution;
        }

        var document = solution.GetDocument(endpoint.Id)!;
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(document.Project)).ShouldHaveSingleItem();

        var actions = await HttpWorkspace.ActionsAsync(document, diagnostic);

        actions.Count.ShouldBe(addFriend ? 1 : 0);
    }

    [Fact(DisplayName = "A malformed friend declaration prevents an unsafe sealing suggestion while editing")]
    public async Task InvalidFriendDoesNotOfferSeal()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("AssemblyInfo.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(null!)]");
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(EndpointClass, SimpleMap, modifiers: "internal");
        var diagnostic = await DiagnosticOnAsync(endpoint, SealedDiagnostic, EndpointClass);

        (await HttpWorkspace.ActionsAsync(endpoint, diagnostic)).ShouldBeEmpty();
    }
}
