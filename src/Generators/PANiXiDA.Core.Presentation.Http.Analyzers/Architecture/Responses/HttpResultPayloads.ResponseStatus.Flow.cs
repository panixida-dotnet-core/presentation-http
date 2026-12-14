using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool IsResponseExpression(SyntaxNode expression, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, bool required)
    {
        var target = returnSite is not null && returnSite.SyntaxTree == declaration.SyntaxTree && declaration.Span.Contains(returnSite.Span)
            ? returnSite : declaration;
        if (expression.SpanStart > target.Span.End && !RunsInFinallyAfter(expression, target))
        {
            return false;
        }

        if (required && CanSkipResponseExpression(expression, declaration, target, model, scope))
        {
            return false;
        }

        if (!required && (IsSkippedByBoundLoop(expression, declaration, model, scope)
            || target == declaration && scope.Invocation is not null && CanReturnBefore(expression, declaration, model, scope, onAllPaths: true)))
        {
            return false;
        }

        for (var node = expression; node != declaration && node.Parent != declaration; node = node.Parent!)
        {
            if (!node.Span.Contains(target.Span) && !IsResponseRegion(node, node.Parent!, target, model, scope, required))
            {
                return false;
            }
        }

        return true;
    }

    private bool CanSkipResponseExpression(SyntaxNode expression, SyntaxNode declaration, SyntaxNode target, SemanticModel model, ResponseScope scope) =>
        target == declaration && scope.Invocation is not null && CanExitBefore(expression, declaration, model, scope)
        || CanSkipLoopResponseWrite(expression, declaration, target, model, scope)
        || CanSkipSwitchResponseWrite(expression, target, model, scope)
        || CanJumpPastResponseWrite(expression, declaration, target, model, scope);

    private bool CanReturnBefore(SyntaxNode expression, SyntaxNode declaration, SemanticModel model, ResponseScope scope, bool onAllPaths = false) => ResponseNodes(declaration)
        .OfType<ReturnStatementSyntax>().Any(exit => exit.Span.End < expression.SpanStart
            && !RunsInFinallyAfter(expression, exit) && IsResponseExpression(exit, declaration, expression, model, scope, required: onAllPaths));

    private bool CanExitBefore(SyntaxNode expression, SyntaxNode declaration, SemanticModel model, ResponseScope scope) =>
        CanReturnBefore(expression, declaration, model, scope)
        || CapturesUnobservedFaults(scope) && CanFaultBefore(expression, declaration, model, scope);

    private static bool CapturesUnobservedFaults(ResponseScope scope) => scope.Method.IsAsync
        && scope.Invocation is { Completion: null } invocation && !HttpOperations.IsObservedAsyncDisposal(invocation.Call) && scope.ReturnSite is null;

    private bool CanJumpPastResponseWrite(SyntaxNode expression, SyntaxNode declaration, SyntaxNode target, SemanticModel model, ResponseScope scope)
    {
        return ResponseNodes(declaration).OfType<GotoStatementSyntax>().Any(jump => jump.Span.End < expression.SpanStart
            && model.GetOperation(jump, cancellationToken) is IBranchOperation branch
            && branch.Target.DeclaringSyntaxReferences.Any(label => label.Span.Start > expression.Span.End && label.Span.Start <= target.Span.End)
            && IsResponseExpression(jump, declaration, expression, model, scope, required: false));
    }

    private static bool RunsInFinallyAfter(SyntaxNode expression, SyntaxNode returnSite) => expression.Ancestors().OfType<FinallyClauseSyntax>()
        .Select(finallyClause => (TryStatementSyntax)finallyClause.Parent!)
        .Any(statement => statement.Block.Span.Contains(returnSite.Span)
            || statement.Catches.Any(catchClause => catchClause.Block.Span.Contains(returnSite.Span)));

    private bool IsResponseRegion(SyntaxNode node, SyntaxNode parent, SyntaxNode target, SemanticModel model, ResponseScope scope, bool required) => parent switch
    {
        IfStatementSyntax branch when node != branch.Condition => !branch.Span.Contains(target.Span)
            && IsSelectedResponseBranch(branch.Condition, node == branch.Statement, model, scope, required),
        ConditionalExpressionSyntax branch when node != branch.Condition => scope.SelectedResultBranch(branch) is { } selected
            ? node.Span.Contains(selected.Span)
            : !branch.Span.Contains(target.Span) && IsSelectedResponseBranch(branch.Condition, node == branch.WhenTrue, model, scope, required),
        SwitchExpressionArmSyntax arm when node == arm.Expression && scope.SelectedResultBranch(arm.Parent!) is { } selected => arm.Span == selected.Span,
        ConditionalAccessExpressionSyntax access => !required || node == access.Expression,
        WhileStatementSyntax loop => node == loop.Condition || IsSelectedResponseBranch(loop.Condition, whenTrue: true, model, scope, required),
        ForStatementSyntax loop => RunsForLoopRegion(loop, node, model, scope, required),
        CatchClauseSyntax clause => IsResponseCatchRegion(clause, node, model, scope, required),
        CommonForEachStatementSyntax loop => RunsForEachRegion(loop, node, model, scope, required),
        SwitchSectionSyntax or SwitchExpressionArmSyntax => !required,
        BinaryExpressionSyntax binary when binary.Right == node && binary.IsKind(SyntaxKind.CoalesceExpression) =>
            scope.SelectedResultBranch(binary) is { } selected ? node.Span.Contains(selected.Span) : !required,
        BinaryExpressionSyntax binary when binary.Right == node && binary.Kind() is SyntaxKind.LogicalAndExpression
            or SyntaxKind.LogicalOrExpression => RunsWithLogicalRight(binary, model, scope, required),
        _ => true
    };

    private bool IsResponseCatchRegion(CatchClauseSyntax clause, SyntaxNode node, SemanticModel model, ResponseScope scope, bool required) =>
        !required && (node == clause.Filter || ResponseCatchCanRun(clause, model, scope));

    private bool IsSelectedResponseBranch(ExpressionSyntax condition, bool whenTrue, SemanticModel model, ResponseScope scope, bool required)
    {
        return ResponseCondition(condition, model, scope) is { } selected ? selected == whenTrue : !required;
    }

    private bool RunsWithLogicalRight(BinaryExpressionSyntax binary, SemanticModel model, ResponseScope scope, bool required)
    {
        if (model.GetOperation(binary, cancellationToken) is IBinaryOperation { OperatorMethod: null } operation
            && HttpOperations.BoundBoolean(operation.LeftOperand, operand => ResponseArgumentOrigin(operand, scope)) is { } left)
        {
            return left == binary.IsKind(SyntaxKind.LogicalAndExpression);
        }

        return !required;
    }

    private bool? ResponseCondition(ExpressionSyntax condition, SemanticModel model, ResponseScope scope)
    {
        var expression = condition.DescendantNodesAndSelf().First(node => node is not (ParenthesizedExpressionSyntax or CheckedExpressionSyntax));
        return HttpOperations.BoundBoolean(model.GetOperation(expression, cancellationToken), operand => ResponseArgumentOrigin(operand, scope));
    }
}
