using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    private const string SimpleMap = """
        public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handler);
        private static NoContent Handler() => TypedResults.NoContent();
        """;

    private static async Task<Solution> ApplyAsync(Document document, Diagnostic diagnostic)
    {
        var action = (await HttpWorkspace.ActionsAsync(document, diagnostic)).ShouldHaveSingleItem();
        return await HttpWorkspace.ApplyAsync(action);
    }

    private static async Task<string> TextAsync(Solution solution, Document document)
    {
        return (await solution.GetDocument(document.Id)!.GetTextAsync(HttpWorkspace.Token)).ToString();
    }
}
