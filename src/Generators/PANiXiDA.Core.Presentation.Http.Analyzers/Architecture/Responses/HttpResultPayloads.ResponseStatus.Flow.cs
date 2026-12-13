using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool IsResponseExpression(ExpressionSyntax expression, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, bool required)
    {
        var target = returnSite is not null && returnSite.SyntaxTree == declaration.SyntaxTree && declaration.Span.Contains(returnSite.Span)
            ? returnSite : declaration;
        if (expression.SpanStart > target.Span.End)
        {
            return false;
        }

        for (SyntaxNode node = expression; node.Parent != declaration; node = node.Parent!)
        {
            if (!node.Span.Contains(target.Span) && !IsResponseRegion(node, node.Parent!, model, scope, required))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsResponseRegion(SyntaxNode node, SyntaxNode parent, SemanticModel model, ResponseScope scope, bool required) => parent switch
    {
        IfStatementSyntax branch when node != branch.Condition => IsSelectedResponseBranch(branch.Condition, node == branch.Statement, model, scope, required),
        ConditionalExpressionSyntax branch when node != branch.Condition => IsSelectedResponseBranch(branch.Condition, node == branch.WhenTrue, model, scope, required),
        ConditionalAccessExpressionSyntax access => !required || node == access.Expression,
        SwitchSectionSyntax or SwitchExpressionArmSyntax or WhileStatementSyntax or ForEachStatementSyntax or ForStatementSyntax => !required,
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
