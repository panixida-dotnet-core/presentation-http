using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<ISwitchExpressionArmOperation> ReachableSwitchArms(ISwitchExpressionOperation selection,
        Func<IOperation, IOperation> resolve) => ReachableSwitchExpressionParts(selection, resolve).OfType<ISwitchExpressionArmOperation>();

    private static IEnumerable<IOperation> BoundSwitchExpressionChildren(ISwitchExpressionOperation selection,
        Func<IOperation, IOperation> resolve) => ReachableSwitchExpressionParts(selection, resolve).Prepend(selection.Value);

    private static IEnumerable<IOperation> ReachableSwitchExpressionParts(ISwitchExpressionOperation selection, Func<IOperation, IOperation> resolve)
    {
        var selected = resolve(selection.Value).ConstantValue;
        foreach (var arm in selection.Arms)
        {
            var match = SwitchPatternMatches(arm.Pattern, selected);
            if (match == false)
            {
                continue;
            }

            var guard = arm.Guard is null ? true : resolve(arm.Guard).ConstantValue.Value as bool?;
            if (guard == false)
            {
                yield return arm.Guard!;
                continue;
            }

            yield return arm;
            if (guard == true && match == true)
            {
                yield break;
            }
        }
    }

    private static bool? SwitchPatternMatches(IPatternOperation pattern, Optional<object?> selected) => pattern switch
    {
        IDiscardPatternOperation => true,
        IConstantPatternOperation constant when selected.HasValue => Equals(selected.Value, constant.Value.ConstantValue.Value),
        _ => null
    };

    private static IEnumerable<IOperation> BoundSwitchChildren(ISwitchOperation selection, Func<IOperation, IOperation> resolve)
    {
        var selected = resolve(selection.Value).ConstantValue;
        return selected.HasValue ? BoundSwitchStatements(selection, selected, resolve).Prepend(selection.Value) : selection.ChildOperations;
    }

    private static IEnumerable<IOperation> BoundSwitchStatements(ISwitchOperation selection, Optional<object?> selected,
        Func<IOperation, IOperation> resolve)
    {
        var included = new HashSet<ISwitchCaseOperation>();
        foreach (var (section, guard) in ReachableSwitchLabels(selection, selected, resolve))
        {
            if (guard is not null)
            {
                yield return guard;
            }

            if (section is not null && included.Add(section))
            {
                foreach (var statement in BoundStatements(section.Body, resolve))
                {
                    yield return statement;
                }
            }
        }
    }

    private static IEnumerable<(ISwitchCaseOperation? Section, IOperation? Guard)> ReachableSwitchLabels(ISwitchOperation selection,
        Optional<object?> selected, Func<IOperation, IOperation> resolve)
    {
        ISwitchCaseOperation? fallback = null;
        var labels = selection.Cases.SelectMany(section => section.Clauses.Select(clause => (section, clause)));
        foreach (var (section, clause) in labels)
        {
            if (clause is IDefaultCaseClauseOperation)
            {
                fallback = section;
                continue;
            }

            var (match, guard) = MatchSwitchLabel(clause, selected);
            if (match == false)
            {
                continue;
            }

            var selectedGuard = guard is null ? true : BoundBoolean(guard, resolve);
            yield return (selectedGuard == false ? null : section, guard);
            if (match == true && selectedGuard == true)
            {
                yield break;
            }
        }

        if (fallback is not null)
        {
            yield return (fallback, null);
        }
    }

    private static (bool? Match, IOperation? Guard) MatchSwitchLabel(ICaseClauseOperation clause, Optional<object?> selected) =>
        clause is IPatternCaseClauseOperation pattern ? (SwitchPatternMatches(pattern.Pattern, selected), pattern.Guard)
            : (Equals(((ISingleValueCaseClauseOperation)clause).Value.ConstantValue.Value, selected.Value), null);
}
