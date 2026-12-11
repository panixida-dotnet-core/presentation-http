using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Authorization;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private static Solution? RemoveAuthorization(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var syntax = node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        var symbols = new HttpSymbols(model.Compilation);
        if (syntax is null || syntax.ContainsDirectives || model.GetOperation(syntax, cancellationToken) is not IInvocationOperation call
            || !new HttpRegistrations(symbols, cancellationToken).IsAuthorization(call) || !HttpAuthorization.CanRemove(call)
            || HttpOperations.Unwrap(HttpOperations.Receiver(call)) is not { Syntax: ExpressionSyntax receiver } source
            || !HttpSymbols.Same(call.Type, source.Type)
            || syntax.DescendantTrivia().Any(trivia => !receiver.FullSpan.Contains(trivia.Span)
                && !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia)))
        {
            return null;
        }

        if (syntax.Parent is ExpressionStatementSyntax statement && receiver is IdentifierNameSyntax)
        {
            if (statement.Parent is not BlockSyntax)
            {
                return null;
            }

            var root = syntax.SyntaxTree.GetRoot(cancellationToken);
            return document.WithSyntaxRoot(root.RemoveNode(statement, SyntaxRemoveOptions.KeepExteriorTrivia)!).Project.Solution;
        }

        if (syntax.Parent is ExpressionStatementSyntax && receiver is not InvocationExpressionSyntax)
        {
            return null;
        }

        return Replace(document, syntax, receiver, cancellationToken);
    }
}
