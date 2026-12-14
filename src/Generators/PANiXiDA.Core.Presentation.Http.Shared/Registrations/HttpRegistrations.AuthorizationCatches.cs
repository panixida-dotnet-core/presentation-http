using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<CatchClauseSyntax> PossibleCatches(TryStatementSyntax attempt, SemanticModel model, HttpOperations.FaultType faultType)
    {
        foreach (var clause in attempt.Catches)
        {
            if (!HttpOperations.CatchMatchesFault(clause, model, faultType, cancellationToken, possible: true))
            {
                continue;
            }

            yield return clause;
            if (clause.Filter is null && HttpOperations.CatchMatchesFault(clause, model, faultType, cancellationToken))
            {
                yield break;
            }
        }
    }
}
