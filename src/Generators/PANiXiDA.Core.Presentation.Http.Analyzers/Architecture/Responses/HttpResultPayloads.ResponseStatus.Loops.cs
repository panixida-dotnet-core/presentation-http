using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private static readonly Func<SyntaxNode, bool> s_isLoop = IsLoop;

    private bool RunsForLoopRegion(ForStatementSyntax loop, SyntaxNode node, SemanticModel model, ResponseScope scope, bool required) =>
        node == loop.Declaration || node == loop.Condition || loop.Initializers.Any(initializer => initializer == node)
        || (!required || node == loop.Statement) && (loop.Condition is null || IsSelectedResponseBranch(loop.Condition, whenTrue: true, model, scope, required));

    private bool RunsForEachRegion(CommonForEachStatementSyntax loop, SyntaxNode node, SemanticModel model, ResponseScope scope, bool required) =>
        !required || node == loop.Expression || loop.AwaitKeyword == default
            && HttpOperations.IsNonEmptyArray(model.GetOperation(loop.Expression, cancellationToken), operand => ResponseArgumentOrigin(operand, scope));

    private bool IsSkippedByBoundLoop(SyntaxNode expression, SyntaxNode declaration, SemanticModel model, ResponseScope scope) =>
        expression.Ancestors().TakeWhile(ancestor => ancestor != declaration).Where(s_isLoop)
            .Select(loop => model.GetOperation(loop, cancellationToken)).OfType<ILoopOperation>()
            .Any(loop => !HttpOperations.IsBoundReachable(loop, expression, operand => ResponseArgumentOrigin(operand, scope)));

    private bool CanSkipLoopResponseWrite(SyntaxNode expression, SyntaxNode declaration, SyntaxNode target, SemanticModel model, ResponseScope scope)
    {
        return expression.Ancestors().TakeWhile(ancestor => ancestor != declaration).Any(loop =>
            !loop.Span.Contains(target.Span) && LoopExitCanSkip(loop, expression) && CanJumpPastResponseWrite(loop, expression, model, scope));
    }

    private static bool LoopExitCanSkip(SyntaxNode loop, SyntaxNode expression) => loop switch
    {
        DoStatementSyntax => true,
        WhileStatementSyntax repeat => repeat.Statement.Span.Contains(expression.Span),
        ForStatementSyntax repeat => repeat.Statement.Span.Contains(expression.Span),
        CommonForEachStatementSyntax repeat => repeat.Statement.Span.Contains(expression.Span),
        _ => false
    };

    private bool CanJumpPastResponseWrite(SyntaxNode loop, SyntaxNode expression, SemanticModel model, ResponseScope scope)
    {
        return HttpOperations.ExecutableNodes(loop).Where(node => node.Span.End < expression.SpanStart)
            .Any(node => JumpsPastLoopResponseWrite(node, loop, expression)
                && IsResponseExpression(node, loop, expression, model, scope, required: false));
    }

    private static bool JumpsPastLoopResponseWrite(SyntaxNode jump, SyntaxNode loop, SyntaxNode expression) => jump switch
    {
        BreakStatementSyntax => BreakExits(jump, loop),
        ContinueStatementSyntax => (loop is CommonForEachStatementSyntax || loop is DoStatementSyntax repeat && repeat.Statement.Span.Contains(expression.Span))
            && jump.Ancestors().First(s_isLoop) == loop,
        _ => false
    };

    private static bool BreakExits(SyntaxNode jump, SyntaxNode target) =>
        jump.Ancestors().First(ancestor => IsLoop(ancestor) || ancestor is SwitchStatementSyntax) == target;

    private static bool IsLoop(SyntaxNode node) => node is DoStatementSyntax or WhileStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax;
}
