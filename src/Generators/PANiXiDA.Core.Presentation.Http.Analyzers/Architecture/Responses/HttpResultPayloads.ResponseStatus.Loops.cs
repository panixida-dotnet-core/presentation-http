using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool CanSkipDoResponseWrite(SyntaxNode expression, SyntaxNode declaration, SyntaxNode target, SemanticModel model, ResponseScope scope)
    {
        return expression.Ancestors().TakeWhile(ancestor => ancestor != declaration).OfType<DoStatementSyntax>()
            .Any(loop => !loop.Span.Contains(target.Span) && CanJumpPastResponseWrite(loop, expression, model, scope));
    }

    private bool CanJumpPastResponseWrite(DoStatementSyntax loop, SyntaxNode expression, SemanticModel model, ResponseScope scope)
    {
        return HttpOperations.ExecutableNodes(loop).Where(node => node.Span.End < expression.SpanStart)
            .Any(node => JumpsPastDoResponseWrite(node, loop, expression)
                && IsResponseExpression(node, loop, expression, model, scope, required: false));
    }

    private static bool JumpsPastDoResponseWrite(SyntaxNode jump, DoStatementSyntax loop, SyntaxNode expression) => jump switch
    {
        BreakStatementSyntax => BreakExits(jump, loop),
        ContinueStatementSyntax => loop.Statement.Span.Contains(expression.Span) && jump.Ancestors().First(IsLoop) == loop,
        _ => false
    };

    private static bool BreakExits(SyntaxNode jump, SyntaxNode target) =>
        jump.Ancestors().First(ancestor => IsLoop(ancestor) || ancestor is SwitchStatementSyntax) == target;

    private static bool IsLoop(SyntaxNode node) => node is DoStatementSyntax or WhileStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax;
}
