using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string PageType = "PaginationResult<ItemResponse>";
    private const string ReadablePage = "public " + PageType + " Page => throw new NotImplementedException();";

    [Theory(DisplayName = "Only one public readable page property and HTTP 200 metadata prove pagination")]
    [InlineData(ReadablePage, 200, false)]
    [InlineData(ReadablePage, 201, true)]
    [InlineData(ReadablePage, null, true)]
    [InlineData("public static " + PageType + " Page => throw new NotImplementedException();", 200, true)]
    [InlineData("public " + PageType + " this[int index] => throw new NotImplementedException();", 200, true)]
    [InlineData("public " + PageType + " Page { private get; set; } = null!;", 200, true)]
    [InlineData("public " + PageType + " Page { set { } }", 200, true)]
    [InlineData(ReadablePage + " public " + PageType + " Other => Page;", 200, true)]
    public async Task PaginationMetadataShape(string members, int? status, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var statusExpression = status?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "Environment.TickCount";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Handle).Produces<WrappedResponse>({{statusExpression}});
            private static IResult Handle([AsParameters] PaginationParameters input) => TypedResults.Ok(new WrappedResponse());
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal sealed class WrappedResponse
            {
                {{members}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PANHTTP017"] : []);
    }

    [Theory(DisplayName = "The pagination rule is optional when the compilation does not expose both library contracts")]
    [InlineData("internal record PaginationResult<T>(T Item);")]
    [InlineData("internal sealed class PaginationParameters;")]
    public async Task OptionalPaginationContracts(string contract)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", "public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent);");
        workspace.Add("Pagination.cs", $$"""
            namespace PANiXiDA.Core.Application.Querying.Pagination;
            {{contract}}
            """);
        var project = workspace.Project;
        var application = project.MetadataReferences.Where(reference =>
            Path.GetFileName(reference.Display) == "PANiXiDA.Core.Application.dll").ShouldHaveSingleItem();
        var imports = project.Documents.Single(document => document.Name == "Imports.cs");
        var text = await imports.GetTextAsync(HttpWorkspace.Token);
        var retained = text.Lines.Select(line => line.ToString()).Where(line => !line.Contains("PANiXiDA.Core.Application.", StringComparison.Ordinal));
        var isolated = project.RemoveMetadataReference(application).GetDocument(imports.Id)!
            .WithText(SourceText.From(string.Join("\n", retained)));

        (await HttpWorkspace.AnalyzeAsync(isolated.Project)).ShouldBeEmpty();
    }
}
