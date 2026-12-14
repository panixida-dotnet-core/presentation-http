using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<IMethodSymbol> ListPatternMethods(IListPatternOperation pattern, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        if (pattern.LengthSymbol is not IPropertySymbol { GetMethod: { } length }
            || IsUnconditionalSlice(pattern) || ListPatternInputIsNull(pattern, resolve))
        {
            yield break;
        }

        yield return length;
        if (!ListLengthMayMatch(pattern, length, compilation))
        {
            yield break;
        }

        if (pattern.IndexerSymbol is IPropertySymbol { GetMethod: { } indexer } && pattern.Patterns.Any(ReadsListElement))
        {
            yield return indexer;
        }

        foreach (var accessor in CapturedSliceAccessors(pattern))
        {
            yield return accessor;
        }
    }

    private static bool IsUnconditionalSlice(IListPatternOperation pattern) =>
        pattern.Patterns.Length == 1 && pattern.Patterns[0] is ISlicePatternOperation { Pattern: null or IDiscardPatternOperation };

    private static bool ListPatternInputIsNull(IListPatternOperation pattern, Func<IOperation, IOperation> resolve)
    {
        var input = pattern.Parent switch
        {
            IIsPatternOperation match => match.Value,
            IPatternCaseClauseOperation clause => ((ISwitchOperation)clause.Parent!.Parent!).Value,
            ISwitchExpressionArmOperation arm => ((ISwitchExpressionOperation)arm.Parent!).Value,
            _ => null
        };
        return input is not null && resolve(input).ConstantValue is { HasValue: true, Value: null };
    }

    private static bool ListLengthMayMatch(IListPatternOperation pattern, IMethodSymbol length, Compilation compilation)
    {
        if (!CanInspectImplementation(length, compilation))
        {
            return true;
        }

        var lengths = MethodBodies(length, compilation, CancellationToken.None)
            .SelectMany(body => ReturnValues(body, compilation)).OfType<IOperation>().Select(value => value.ConstantValue.Value)
            .Distinct().Take(2).ToArray();
        return lengths.Length != 1 || lengths[0] is not int count || MatchesListSize(pattern, count);
    }

    private static bool MatchesListSize(IListPatternOperation pattern, int count) =>
        pattern.Patterns.Any(element => element is ISlicePatternOperation) ? count >= pattern.Patterns.Length - 1 : count == pattern.Patterns.Length;

    private static bool ReadsListElement(IPatternOperation element) =>
        element is not (ISlicePatternOperation or IDiscardPatternOperation);

    private static IEnumerable<IMethodSymbol> CapturedSliceAccessors(IListPatternOperation pattern) =>
        pattern.Patterns.OfType<ISlicePatternOperation>()
            .Where(slice => slice.Pattern is IDeclarationPatternOperation { DeclaredSymbol: not null })
            .Select(slice => slice.SliceSymbol is IPropertySymbol property ? property.GetMethod : slice.SliceSymbol as IMethodSymbol)
            .OfType<IMethodSymbol>();
}
