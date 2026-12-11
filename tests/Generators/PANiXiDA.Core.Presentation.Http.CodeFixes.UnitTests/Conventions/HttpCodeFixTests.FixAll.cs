using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers;
using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Fix All tolerates duplicate and stale results returned from a diagnostic service")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixAllWithDiagnosticSnapshots(bool stale)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var document = workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, TypedResults.NoContent)
                .AllowAnonymous().AllowAnonymous();
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(RedundantAuthorizationDiagnostic);
        var provider = new HttpConventionCodeFixProvider();
        var supplied = new FixedDiagnostics([diagnostic, diagnostic, Diagnostic.Create(diagnostic.Descriptor, Location.None, "AllowAnonymous")]);
        var target = stale ? document.WithText(SourceText.From((await document.GetTextAsync(HttpWorkspace.Token)).ToString() + "\n")) : document;
        var context = new FixAllContext(target, provider, FixAllScope.Document, diagnostic.Id, [diagnostic.Id], supplied, HttpWorkspace.Token);

        var fix = await provider.GetFixAllProvider().GetFixAsync(context);

        if (stale)
        {
            fix.ShouldBeNull();
            return;
        }

        var solution = await HttpWorkspace.ApplyAsync(fix.ShouldNotBeNull());
        (await HttpWorkspace.AnalyzeAsync(solution.GetProject(target.Project.Id)!)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "A workspace document without syntax or compiler services cannot offer an HTTP code fix")]
    public async Task WorkspaceWithoutCompilerServices()
    {
        using var workspace = new AdhocWorkspace(MefHostServices.Create(
            MefHostServices.DefaultAssemblies.Add(typeof(TextProjectLanguageService).Assembly)));
        var project = workspace.AddProject("Text", TextProjectLanguageService.LanguageName);
        var document = workspace.AddDocument(project.Id, "Endpoint.txt", SourceText.From("List"));
        var node = SyntaxFactory.IdentifierName("List");
        var descriptor = new HttpArchitectureAnalyzer().SupportedDiagnostics.Single(rule => rule.Id == EndpointSuffixDiagnostic);
        var diagnostic = Diagnostic.Create(descriptor, Location.Create("Endpoint.txt", new TextSpan(0, 4), default));
        var actions = await HttpWorkspace.ActionsAsync(document, diagnostic);

        actions.ShouldBeEmpty();
        (await HttpEdits.ApplyAsync(document, node, diagnostic, HttpWorkspace.Token)).ShouldBeNull();
    }

    private sealed class FixedDiagnostics(Diagnostic[] diagnostics) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            return Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
        }

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return Task.FromResult(Enumerable.Empty<Diagnostic>());
        }

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
        }
    }
}
