using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ResponseStatusAfterTry(TryStatementSyntax attempt, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        if (!IsResponseExpression(attempt, declaration, returnSite, model, scope, required: true))
        {
            return nonOk && !MayRestoreOkIn(attempt, declaration, returnSite, model, scope, inspected);
        }

        var beforeFinally = JoinTryResponseStatus(attempt, returnSite, model, scope, inspected, nonOk);
        return attempt.Finally is { Block: var block } ? ResponseStatusIn(block, block, model, scope, inspected, beforeFinally) : beforeFinally;
    }

    private bool JoinTryResponseStatus(TryStatementSyntax attempt, SyntaxNode? returnSite, SemanticModel model, ResponseScope scope,
        List<ResponseScope> inspected, bool nonOk)
    {
        var block = attempt.Block;
        var normalStatus = ResponseStatusIn(block, block, model, scope, inspected, nonOk);
        if (attempt.Catches.Count == 0 || ContainsResponseReturn(block, returnSite))
        {
            return normalStatus;
        }

        var beforeCatch = nonOk && !MayRestoreOkIn(block, block, returnSite, model, scope, inspected)
            && !attempt.Catches.Any(clause => clause.Filter is { } filter
                && MayRestoreOkIn(filter, attempt, returnSite, model, scope, inspected));
        var catches = attempt.Catches.Where(clause => ResponseCatchCanRun(clause, model, scope)).ToArray();
        if (catches.FirstOrDefault(clause => ContainsResponseReturn(clause.Block, returnSite)) is { Block: var selected })
        {
            return ResponseStatusIn(selected, selected, model, scope, inspected, beforeCatch);
        }

        var capturesFaults = CapturesUnobservedFaults(scope);
        return (normalStatus || !capturesFaults && ExitsBeforeResponse(block, returnSite, model)) && catches.All(clause =>
            !capturesFaults && ExitsBeforeResponse(clause.Block, returnSite, model)
            || ResponseStatusIn(clause.Block, clause.Block, model, scope, inspected, beforeCatch));
    }

    private bool ResponseCatchCanRun(CatchClauseSyntax clause, SemanticModel model, ResponseScope scope) =>
        clause.Filter is null || ResponseCondition(clause.Filter.FilterExpression, model, scope) is not false;

    private static bool ContainsResponseReturn(BlockSyntax block, SyntaxNode? returnSite) => returnSite is not null
        && block.SyntaxTree == returnSite.SyntaxTree && block.Span.Contains(returnSite.Span);
}
