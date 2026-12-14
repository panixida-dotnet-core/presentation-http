using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<(CatchClauseSyntax Clause, bool CatchesFault)> PossibleCatches(TryStatementSyntax attempt, SemanticModel model,
        MappingScope scope, HttpOperations.FaultType faultType)
    {
        foreach (var clause in attempt.Catches)
        {
            if (!HttpOperations.CatchMatchesFault(clause, model, faultType, cancellationToken, possible: true))
            {
                continue;
            }

            var filter = HttpOperations.CatchFilterValue(clause, model, operand => BoundMappingOperand(scope, operand), cancellationToken);
            if (filter is false)
            {
                continue;
            }

            var catchesFault = filter is true && HttpOperations.CatchMatchesFault(clause, model, faultType, cancellationToken);
            yield return (clause, catchesFault);
            if (catchesFault)
            {
                yield break;
            }
        }
    }

    private bool RecoversMappingFault(TryStatementSyntax attempt, SemanticModel model, MappingScope scope,
        HttpOperations.FaultType faultType, bool requireContinuation)
    {
        foreach (var (clause, catchesFault) in PossibleCatches(attempt, model, scope, faultType))
        {
            if (requireContinuation && !MappingCatchReachesPolicy(clause, model))
            {
                return false;
            }

            if (catchesFault)
            {
                return true;
            }
        }

        return false;
    }

    private static bool MappingCatchReachesPolicy(CatchClauseSyntax clause, SemanticModel model)
    {
        var flow = model.AnalyzeControlFlow(clause.Block);
        return flow.EndPointIsReachable && flow.ExitPoints.IsEmpty;
    }
}
