using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<CatchClauseSyntax> PossibleCatches(TryStatementSyntax attempt, SemanticModel model, MappingFaultType faultType)
    {
        foreach (var clause in attempt.Catches)
        {
            if (!CatchMatchesFault(clause, model, faultType, possible: true))
            {
                continue;
            }

            yield return clause;
            if (clause.Filter is null && CatchMatchesFault(clause, model, faultType))
            {
                yield break;
            }
        }
    }

    private bool CatchMatchesFault(CatchClauseSyntax clause, SemanticModel model, MappingFaultType fault, bool possible = false)
    {
        if (clause.Declaration is null)
        {
            return true;
        }

        if (fault.Type is not { } faultType)
        {
            return possible;
        }

        var catchType = model.GetTypeInfo(clause.Declaration.Type, cancellationToken).Type!;
        return CanCatch(faultType, catchType) || possible && !fault.IsExact && CanCatch(catchType, faultType);

        bool CanCatch(ITypeSymbol source, ITypeSymbol target) => model.Compilation.ClassifyCommonConversion(source, target)
            is { IsImplicit: true, IsReference: true } or { IsIdentity: true };
    }
}
