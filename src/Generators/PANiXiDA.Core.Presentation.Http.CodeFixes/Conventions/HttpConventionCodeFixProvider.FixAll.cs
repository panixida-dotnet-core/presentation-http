using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

public sealed partial class HttpConventionCodeFixProvider
{
    private sealed class ConventionFixAll : FixAllProvider
    {
        internal static readonly ConventionFixAll Instance = new();

        public override async Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        {
            var id = HttpSymbols.SingleOrDefaultIfUnique(fixAllContext.DiagnosticIds) ?? fixAllContext.CodeActionEquivalenceKey;
            if (id is null)
            {
                return null;
            }

            var cancellationToken = fixAllContext.CancellationToken;
            var diagnostics = await GetDiagnosticsAsync(fixAllContext).ConfigureAwait(false);
            var edits = new List<(DocumentId Document, SyntaxAnnotation Annotation, Diagnostic Diagnostic)>();
            var solution = fixAllContext.Solution;
            foreach (var group in diagnostics.Where(diagnostic => diagnostic.Id == id)
                .Where(diagnostic => diagnostic.Location.SourceTree is not null)
                .GroupBy(diagnostic => diagnostic.Location.SourceTree))
            {
                if (fixAllContext.Solution.GetDocument(group.Key!) is not { } document
                    || await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root)
                {
                    continue;
                }

                var annotations = new Dictionary<SyntaxNode, SyntaxAnnotation>();
                foreach (var diagnostic in group.OrderBy(item => item.Location.SourceSpan.Start))
                {
                    var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
                    if (!annotations.TryGetValue(node, out var annotation))
                    {
                        annotation = new SyntaxAnnotation();
                        annotations.Add(node, annotation);
                    }

                    edits.Add((document.Id, annotation, diagnostic));
                }

                solution = solution.WithDocumentSyntaxRoot(document.Id, root.ReplaceNodes(annotations.Keys,
                    (original, updated) => updated.WithAdditionalAnnotations(annotations[original])));
            }

            var changed = false;
            foreach (var edit in edits)
            {
                var document = solution.GetDocument(edit.Document)!;
                var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
                if (root?.GetAnnotatedNodes(edit.Annotation).SingleOrDefault() is { } node
                    && await HttpEdits.ApplyAsync(document, node, edit.Diagnostic, cancellationToken).ConfigureAwait(false) is { } updated)
                {
                    solution = updated;
                    changed = true;
                }
            }

            return changed ? CodeAction.Create(ActionTitle(id), _ => Task.FromResult(solution), id) : null;
        }

        private static async Task<IEnumerable<Diagnostic>> GetDiagnosticsAsync(FixAllContext context)
        {
            if (context.Scope == FixAllScope.Document && context.Document is { } document)
            {
                return await context.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false);
            }

            var projects = context.Scope == FixAllScope.Solution ? context.Solution.Projects : [context.Project];
            var results = await Task.WhenAll(projects.Where(project => project.Language == LanguageNames.CSharp)
                .Select(context.GetAllDiagnosticsAsync)).ConfigureAwait(false);
            return results.SelectMany(result => result);
        }
    }
}
