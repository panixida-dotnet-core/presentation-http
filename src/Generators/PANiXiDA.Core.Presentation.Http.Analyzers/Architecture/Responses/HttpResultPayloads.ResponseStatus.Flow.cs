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

        if (required && (target == declaration && scope.Invocation is not null && CanReturnBefore(expression, declaration, model, scope)
            || CanSkipDoResponseWrite(expression, declaration, target, model, scope)))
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
        TryStatementSyntax attempt when node == attempt.Block => !required || attempt.Catches.All(clause => CaughtPathExits(clause, target, model)),
        CatchClauseSyntax or SwitchSectionSyntax or SwitchExpressionArmSyntax or WhileStatementSyntax or CommonForEachStatementSyntax or ForStatementSyntax => !required,
        BinaryExpressionSyntax binary when binary.Right == node && binary.Kind() is SyntaxKind.LogicalAndExpression
            or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression => !required,
        _ => true
    };

    private static bool CaughtPathExits(CatchClauseSyntax clause, SyntaxNode target, SemanticModel model)
    {
        var flow = model.AnalyzeControlFlow(clause.Block);
        return flow is { Succeeded: true, EndPointIsReachable: false } && flow.ExitPoints.All(exit =>
            exit is ReturnStatementSyntax && clause.Span.End < target.SpanStart);
    }

    private bool IsSelectedResponseBranch(ExpressionSyntax condition, bool whenTrue, SemanticModel model, ResponseScope scope, bool required)
    {
        return ResponseCondition(condition, model, scope) is { } selected ? selected == whenTrue : !required;
    }

    private bool? ResponseCondition(ExpressionSyntax condition, SemanticModel model, ResponseScope scope) =>
        model.GetOperation(condition, cancellationToken) is { } operation
            && ResponseArgumentOrigin(operation, scope).ConstantValue is { HasValue: true, Value: bool selected } ? selected : null;
}
