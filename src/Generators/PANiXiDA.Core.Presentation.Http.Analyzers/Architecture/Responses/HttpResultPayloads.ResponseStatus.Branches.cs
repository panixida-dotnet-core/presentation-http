using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ResponseStatusIn(SyntaxNode region, SyntaxNode declaration, SemanticModel model,
        ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        var returnSite = scope.ReturnSite;
        return region.DescendantNodesAndSelf(node => node is not IfStatementSyntax
                && (node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
            .Where(node => node is IfStatementSyntax || node != declaration && node is ExpressionSyntax)
            .OrderBy(node => node.Span.End).ThenByDescending(node => node.SpanStart)
            .Aggregate(nonOk, (status, node) => ResponseStatusAfter(node, declaration, returnSite, model, scope, inspected, status));
    }

    private bool ResponseStatusAfterConditional(IfStatementSyntax conditional, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        if (!IsResponseExpression(conditional, declaration, returnSite, model, scope, required: true))
        {
            return nonOk && !MayRestoreOkIn(conditional, declaration, returnSite, model, scope, inspected);
        }

        var beforeBranches = ResponseStatusIn(conditional.Condition, declaration, model, scope, inspected, nonOk);
        var selected = ResponseBranchForReturn(conditional, returnSite) ?? ResponseCondition(conditional.Condition, model, scope);
        return selected switch
        {
            true => ResponseStatusIn(conditional.Statement, conditional.Statement, model, scope, inspected, beforeBranches),
            false => ResponseStatusInElse(conditional.Else, model, scope, inspected, beforeBranches),
            _ => ResponseStatusIn(conditional.Statement, conditional.Statement, model, scope, inspected, beforeBranches)
                && ResponseStatusInElse(conditional.Else, model, scope, inspected, beforeBranches)
        };
    }

    private bool ResponseStatusInElse(ElseClauseSyntax? alternative, SemanticModel model, ResponseScope scope,
        List<ResponseScope> inspected, bool nonOk) => alternative is null ? nonOk
        : ResponseStatusIn(alternative.Statement, alternative.Statement, model, scope, inspected, nonOk);

    private static bool? ResponseBranchForReturn(IfStatementSyntax conditional, SyntaxNode? returnSite)
    {
        if (returnSite is null || returnSite.SyntaxTree != conditional.SyntaxTree)
        {
            return null;
        }

        if (conditional.Statement.Span.Contains(returnSite.Span))
        {
            return true;
        }

        return conditional.Else?.Statement.Span.Contains(returnSite.Span) == true ? false : null;
    }
}
