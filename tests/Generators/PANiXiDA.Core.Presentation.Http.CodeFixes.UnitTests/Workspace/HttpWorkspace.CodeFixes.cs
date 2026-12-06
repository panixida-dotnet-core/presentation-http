using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

using PANiXiDA.Core.Presentation.Http.CodeFixes;

namespace PANiXiDA.Core.Presentation.Http.Tests.Workspace;

internal sealed partial class HttpWorkspace
{
    internal static async Task<IReadOnlyList<CodeAction>> ActionsAsync(Document document, Diagnostic diagnostic)
    {
        var actions = new List<CodeAction>();
        await new HttpConventionCodeFixProvider().RegisterCodeFixesAsync(
            new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), Token));
        return actions;
    }

    internal static async Task<Solution> ApplyAsync(CodeAction action)
    {
        return (await action.GetOperationsAsync(Token)).OfType<ApplyChangesOperation>().ShouldHaveSingleItem().ChangedSolution;
    }

    internal static async Task<CodeAction?> FixAllAsync(Document document, string[] ids, string? equivalenceKey, FixAllScope scope)
    {
        var provider = new HttpConventionCodeFixProvider();
        var context = new FixAllContext(document, provider, scope, equivalenceKey!, ids, new SolutionDiagnostics(), Token);
        return await provider.GetFixAllProvider().GetFixAsync(context);
    }

    private sealed class SolutionDiagnostics : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            var tree = await document.GetSyntaxTreeAsync(cancellationToken);
            return (await AnalyzeAsync(document.Project)).Where(diagnostic => diagnostic.Location.SourceTree == tree);
        }

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return Task.FromResult(Enumerable.Empty<Diagnostic>());
        }

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return await AnalyzeAsync(project);
        }
    }
}
