using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<CatchClauseSyntax> PossibleCatches(TryStatementSyntax attempt, SemanticModel model, ITypeSymbol? faultType)
    {
        foreach (var clause in attempt.Catches)
        {
            if (faultType is not null && !CatchMatchesFault(clause, model, faultType))
            {
                continue;
            }

            yield return clause;
            if (faultType is not null && clause.Filter is null)
            {
                yield break;
            }
        }
    }

    private bool CatchMatchesFault(CatchClauseSyntax clause, SemanticModel model, ITypeSymbol? faultType)
    {
        if (clause.Declaration is null)
        {
            return true;
        }

        var catchType = model.GetTypeInfo(clause.Declaration.Type, cancellationToken).Type!;
        return faultType is not null && model.Compilation.ClassifyCommonConversion(faultType, catchType)
            is { IsImplicit: true, IsReference: true } or { IsIdentity: true };
    }
}
