using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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

        if (required && target == declaration && scope.Invocation is not null && CanReturnBefore(expression, declaration, model, scope))
        {
            return false;
        }

        for (SyntaxNode node = expression; node.Parent != declaration; node = node.Parent!)
        {
            if (!node.Span.Contains(target.Span) && !IsResponseRegion(node, node.Parent!, target, model, scope, required))
            {
                return false;
            }
        }

        return true;
    }

    private bool CanReturnBefore(SyntaxNode expression, SyntaxNode declaration, SemanticModel model, ResponseScope scope) => ResponseNodes(declaration)
        .OfType<ReturnStatementSyntax>().Any(exit => exit.Span.End < expression.SpanStart
            && !RunsInFinallyAfter(expression, exit) && IsResponseExpression(exit, declaration, expression, model, scope, required: false));

    private static bool RunsInFinallyAfter(SyntaxNode expression, SyntaxNode returnSite) => expression.Ancestors().OfType<FinallyClauseSyntax>()
        .Select(finallyClause => (TryStatementSyntax)finallyClause.Parent!)
        .Any(statement => statement.Block.Span.Contains(returnSite.Span)
            || statement.Catches.Any(catchClause => catchClause.Block.Span.Contains(returnSite.Span)));

    private bool IsResponseRegion(SyntaxNode node, SyntaxNode parent, SyntaxNode target, SemanticModel model, ResponseScope scope, bool required) => parent switch
    {
        IfStatementSyntax branch when node != branch.Condition => !branch.Span.Contains(target.Span)
            && IsSelectedResponseBranch(branch.Condition, node == branch.Statement, model, scope, required),
        ConditionalExpressionSyntax branch when node != branch.Condition => !branch.Span.Contains(target.Span)
            && IsSelectedResponseBranch(branch.Condition, node == branch.WhenTrue, model, scope, required),
        ConditionalAccessExpressionSyntax access => !required || node == access.Expression,
        CatchClauseSyntax or SwitchSectionSyntax or SwitchExpressionArmSyntax or WhileStatementSyntax or ForEachStatementSyntax or ForStatementSyntax => !required,
        BinaryExpressionSyntax binary when binary.Right == node && binary.Kind() is SyntaxKind.LogicalAndExpression
            or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression => !required,
        _ => true
    };

    private bool IsSelectedResponseBranch(ExpressionSyntax condition, bool whenTrue, SemanticModel model, ResponseScope scope, bool required)
    {
        var operation = model.GetOperation(condition, cancellationToken);
        return operation is not null && ResponseArgumentOrigin(operation, scope).ConstantValue is { HasValue: true, Value: bool selected }
            ? selected == whenTrue : !required;
    }
}
