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
        if (attempt.Catches.FirstOrDefault(clause => ContainsResponseReturn(clause.Block, returnSite)) is { Block: var selected })
        {
            return ResponseStatusIn(selected, selected, model, scope, inspected, beforeCatch);
        }

        return (normalStatus || ExitsBeforeResponse(block, returnSite, model)) && attempt.Catches.All(clause =>
            ExitsBeforeResponse(clause.Block, returnSite, model) || ResponseStatusIn(clause.Block, clause.Block, model, scope, inspected, beforeCatch));
    }

    private static bool ContainsResponseReturn(BlockSyntax block, SyntaxNode? returnSite) => returnSite is not null
        && block.SyntaxTree == returnSite.SyntaxTree && block.Span.Contains(returnSite.Span);

    private static bool ExitsBeforeResponse(BlockSyntax block, SyntaxNode? returnSite, SemanticModel model)
    {
        var flow = model.AnalyzeControlFlow(block);
        return flow is { Succeeded: true, EndPointIsReachable: false } && flow.ExitPoints.All(exit =>
            exit is ReturnStatementSyntax && returnSite?.SyntaxTree == block.SyntaxTree && block.Span.End < returnSite.SpanStart);
    }
}
