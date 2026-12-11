using System.Collections.Immutable;
using System.Composition;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

/// <summary>
/// Applies HTTP convention fixes whose effect can be determined from the source.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(HttpConventionCodeFixProvider)), Shared]
public sealed partial class HttpConventionCodeFixProvider : CodeFixProvider
{
    private const string SealTitle = "Seal HTTP type";
    private const string GetOnlyTitle = "Make metadata get-only";
    private const string RouteNameTitle = "Use the registered endpoint name";
    private const string MapperTitle = "Pass the existing mapper call directly";
    private const string AuthorizationTitle = "Remove redundant authorization";
    private const string NamespaceTitle = "Match the namespace to the HTTP feature folder";
    private const string RenameTitle = "Rename HTTP type";

    private static readonly (string Id, string Title)[] s_fixes =
    [
        (HttpDiagnosticIds.GroupLayout, NamespaceTitle),
        (HttpDiagnosticIds.GroupTypeName, RenameTitle),
        (HttpDiagnosticIds.GroupProperty, GetOnlyTitle),
        (HttpDiagnosticIds.EndpointLayout, NamespaceTitle),
        (HttpDiagnosticIds.EndpointSuffix, RenameTitle),
        (HttpDiagnosticIds.Sealed, SealTitle),
        (HttpDiagnosticIds.MapperSuffix, RenameTitle),
        (HttpDiagnosticIds.Colocation, NamespaceTitle),
        (HttpDiagnosticIds.CreatedRoute, RouteNameTitle),
        (HttpDiagnosticIds.MediatorMapping, MapperTitle),
        (HttpDiagnosticIds.DuplicateAuthorization, AuthorizationTitle)
    ];

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = [.. s_fixes.Select(fix => fix.Id)];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider()
    {
        return ConventionFixAll.Instance;
    }

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            var updated = await HttpEdits.ApplyAsync(context.Document, node, diagnostic, context.CancellationToken).ConfigureAwait(false);
            if (updated is not null)
            {
                context.RegisterCodeFix(CodeAction.Create(ActionTitle(diagnostic.Id), _ => Task.FromResult(updated), diagnostic.Id), diagnostic);
            }
        }
    }

    private static string ActionTitle(string id)
    {
        return s_fixes.Single(fix => fix.Id == id).Title;
    }
}
