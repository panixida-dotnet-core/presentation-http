using System.Collections.Immutable;
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

/// <summary>
/// Applies HTTP convention fixes whose effect can be determined from the source.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(HttpConventionCodeFixProvider)), Shared]
public sealed class HttpConventionCodeFixProvider : CodeFixProvider
{
    private const string Title = "Apply HTTP convention";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } =
    [
        HttpDiagnosticIds.GroupLayout, HttpDiagnosticIds.GroupTypeName, HttpDiagnosticIds.GroupProperty,
        HttpDiagnosticIds.EndpointLayout, HttpDiagnosticIds.EndpointSuffix, HttpDiagnosticIds.Sealed,
        HttpDiagnosticIds.MapperSuffix, HttpDiagnosticIds.Colocation, HttpDiagnosticIds.CreatedRoute,
        HttpDiagnosticIds.MediatorMapping, HttpDiagnosticIds.DuplicateAuthorization
    ];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
    {
        return ConventionFixAll.Instance;
    }

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || !context.Document.SupportsSemanticModel)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            var updated = await HttpEdits.ApplyAsync(context.Document, node, diagnostic, context.CancellationToken).ConfigureAwait(false);
            if (updated is not null)
            {
                context.RegisterCodeFix(CodeAction.Create(ActionTitle(diagnostic.Id), _ => Task.FromResult(updated), Title), diagnostic);
            }
        }
    }

    private static string ActionTitle(string id)
    {
        return id switch
        {
            HttpDiagnosticIds.Sealed => "Seal HTTP type",
            HttpDiagnosticIds.GroupProperty => "Make metadata get-only",
            HttpDiagnosticIds.CreatedRoute => "Use the registered endpoint name",
            HttpDiagnosticIds.MediatorMapping => "Pass the existing mapper call directly",
            HttpDiagnosticIds.DuplicateAuthorization => "Remove redundant authorization",
            HttpDiagnosticIds.GroupLayout or HttpDiagnosticIds.EndpointLayout or HttpDiagnosticIds.Colocation => "Match the namespace to the HTTP feature folder",
            _ => "Rename HTTP type"
        };
    }

    private sealed class ConventionFixAll : FixAllProvider
    {
        internal static readonly ConventionFixAll Instance = new();

        public override async Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
        {
            var cancellationToken = fixAllContext.CancellationToken;
            var diagnostics = await GetDiagnosticsAsync(fixAllContext).ConfigureAwait(false);
            var edits = new List<(DocumentId Document, SyntaxAnnotation Annotation, Diagnostic Diagnostic)>();
            var solution = fixAllContext.Solution;
            foreach (var group in diagnostics.Where(diagnostic => diagnostic.Location.SourceTree is not null)
                .GroupBy(diagnostic => diagnostic.Location.SourceTree))
            {
                if (fixAllContext.Solution.GetDocument(group.Key!) is not { } document
                    || await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false) is not { } root)
                {
                    continue;
                }

                var annotations = new Dictionary<SyntaxNode, SyntaxAnnotation>();
                foreach (var diagnostic in group.OrderBy(item => item.Location.SourceSpan.Start).ThenBy(item => item.Id, StringComparer.Ordinal))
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
            foreach (var edit in edits.OrderBy(edit => EditOrder(edit.Diagnostic.Id)))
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

            return changed ? CodeAction.Create(Title, _ => Task.FromResult(solution), Title) : null;
        }

        private static int EditOrder(string id)
        {
            return id switch
            {
                HttpDiagnosticIds.GroupLayout or HttpDiagnosticIds.EndpointLayout or HttpDiagnosticIds.Colocation => 0,
                HttpDiagnosticIds.GroupTypeName or HttpDiagnosticIds.EndpointSuffix or HttpDiagnosticIds.MapperSuffix => 1,
                HttpDiagnosticIds.CreatedRoute or HttpDiagnosticIds.MediatorMapping => 3,
                _ => 2
            };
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
