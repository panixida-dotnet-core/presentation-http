using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ResponseStatusIn(SyntaxNode region, SyntaxNode declaration, SemanticModel model,
        ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        var returnSite = scope.ReturnSite;
        return region.DescendantNodesAndSelf(node => !IsResponseBranch(node)
                && (node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
            .Where(node => IsResponseBranch(node) || IsDisposalSite(node) || node != declaration && node is ExpressionSyntax)
            .OrderBy(ResponseEffectOrder).ThenByDescending(node => node.SpanStart)
            .Aggregate(nonOk, (status, node) => ResponseStatusAfter(node, declaration, returnSite, model, scope, inspected, status));
    }

    private static int ResponseEffectOrder(SyntaxNode node) => node is BaseObjectCreationExpressionSyntax { Initializer: { } initializer }
        ? initializer.SpanStart : HttpOperations.SuspensionSite(node).Span.End;

    private static bool IsResponseBranch(SyntaxNode node) =>
        node is IfStatementSyntax or ConditionalExpressionSyntax or SwitchStatementSyntax or TryStatementSyntax;

    private bool ResponseStatusAfterConditional(ConditionalExpressionSyntax conditional, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        if (!IsResponseExpression(conditional, declaration, returnSite, model, scope, required: true))
        {
            return nonOk && !MayRestoreOkIn(conditional, declaration, returnSite, model, scope, inspected);
        }

        var beforeBranches = ResponseStatusIn(conditional.Condition, declaration, model, scope, inspected, nonOk);
        var choice = scope.SelectedResultBranch(conditional) is { } selected
            ? conditional.WhenTrue.Span.Contains(selected.Span)
            : ResponseCondition(conditional.Condition, model, scope);
        return (choice == false || ResponseStatusIn(conditional.WhenTrue, conditional, model, scope, inspected, beforeBranches))
            && (choice == true || ResponseStatusIn(conditional.WhenFalse, conditional, model, scope, inspected, beforeBranches));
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
            _ => JoinResponseBranches(conditional, returnSite, model, scope, inspected, beforeBranches)
        };
    }

    private bool JoinResponseBranches(IfStatementSyntax conditional, SyntaxNode? returnSite, SemanticModel model, ResponseScope scope,
        List<ResponseScope> inspected, bool nonOk)
    {
        var capturesFaults = CapturesUnobservedFaults(scope);
        return (!capturesFaults && ExitsBeforeResponse(conditional.Statement, returnSite, model)
                || ResponseStatusIn(conditional.Statement, conditional.Statement, model, scope, inspected, nonOk))
            && (!capturesFaults && ExitsBeforeResponse(conditional.Else?.Statement, returnSite, model)
                || ResponseStatusInElse(conditional.Else, model, scope, inspected, nonOk));
    }

    private static bool ExitsBeforeResponse(StatementSyntax? branch, SyntaxNode? returnSite, SemanticModel model)
    {
        return branch is not null && ExitsBeforeResponse(model.AnalyzeControlFlow(branch), branch, returnSite);
    }

    private static bool ExitsBeforeResponse(ControlFlowAnalysis? flow, SyntaxNode region, SyntaxNode? returnSite)
    {
        return flow is { Succeeded: true, EndPointIsReachable: false } && flow.ExitPoints.All(exit =>
            exit is ReturnStatementSyntax && returnSite?.SyntaxTree == region.SyntaxTree && region.Span.End < returnSite.SpanStart);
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
