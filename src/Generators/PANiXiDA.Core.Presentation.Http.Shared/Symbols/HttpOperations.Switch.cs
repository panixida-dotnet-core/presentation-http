using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<ISwitchExpressionArmOperation> ReachableSwitchArms(ISwitchExpressionOperation selection,
        Func<IOperation, IOperation> resolve) => ReachableSwitchExpressionParts(selection, resolve).OfType<ISwitchExpressionArmOperation>();

    internal static Optional<ISwitchCaseOperation?> SelectedConstantSwitchSection(ISwitchOperation selection, Func<IOperation, IOperation> resolve)
    {
        var value = BoundSwitchSelector(selection.Value, resolve);
        return value.HasValue ? new Optional<ISwitchCaseOperation?>(ReachableSwitchLabels(selection, value, resolve).First().Section) : default;
    }

    internal static IEnumerable<(ISwitchCaseOperation? Section, IPatternOperation? Pattern, IOperation? Guard)> ReachableSwitchLabels(ISwitchOperation selection,
        Func<IOperation, IOperation> resolve) => ReachableSwitchLabels(selection, BoundSwitchSelector(selection.Value, resolve), resolve);

    private static Optional<object?> BoundSwitchSelector(IOperation selector, Func<IOperation, IOperation> resolve)
    {
        var value = BoundConstant(selector, resolve);
        if (!value.HasValue && BoundBoolean(selector, resolve) is { } boolean)
        {
            value = new Optional<object?>(boolean);
        }

        return value;
    }

    private static IEnumerable<IOperation> BoundSwitchExpressionChildren(ISwitchExpressionOperation selection,
        Func<IOperation, IOperation> resolve) => ReachableSwitchExpressionParts(selection, resolve).Prepend(selection.Value);

    private static IEnumerable<IOperation> ReachableSwitchExpressionParts(ISwitchExpressionOperation selection, Func<IOperation, IOperation> resolve)
    {
        var selected = BoundSwitchSelector(selection.Value, resolve);
        foreach (var arm in selection.Arms)
        {
            var match = SwitchPatternMatches(arm.Pattern, selected);
            if (match == false)
            {
                continue;
            }

            var guard = arm.Guard is null ? true : BoundBoolean(arm.Guard, resolve);
            if (guard == false)
            {
                yield return arm.Pattern;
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

    private static IEnumerable<IOperation> BoundSwitchChildren(ISwitchOperation selection, Func<IOperation, IOperation> resolve) =>
        BoundSwitchStatements(selection, resolve).Prepend(selection.Value);

    private static IEnumerable<IOperation> BoundSwitchStatements(ISwitchOperation selection,
        Func<IOperation, IOperation> resolve)
    {
        var included = new HashSet<ISwitchCaseOperation>();
        foreach (var (section, pattern, guard) in ReachableSwitchLabels(selection, resolve))
        {
            if (pattern is not null)
            {
                yield return pattern;
            }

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

    private static IEnumerable<(ISwitchCaseOperation? Section, IPatternOperation? Pattern, IOperation? Guard)> ReachableSwitchLabels(ISwitchOperation selection,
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

            var (match, pattern, guard) = MatchSwitchLabel(clause, selected);
            if (match == false)
            {
                continue;
            }

            var selectedGuard = guard is null ? true : BoundBoolean(guard, resolve);
            yield return (selectedGuard == false ? null : section, pattern, guard);
            if (match == true && selectedGuard == true)
            {
                yield break;
            }
        }

        yield return (fallback, null, null);
    }

    private static (bool? Match, IPatternOperation? Pattern, IOperation? Guard) MatchSwitchLabel(ICaseClauseOperation clause, Optional<object?> selected)
    {
        if (clause is IPatternCaseClauseOperation pattern)
        {
            return (SwitchPatternMatches(pattern.Pattern, selected), pattern.Pattern, pattern.Guard);
        }

        bool? match = selected.HasValue ? Equals(((ISingleValueCaseClauseOperation)clause).Value.ConstantValue.Value, selected.Value) : null;
        return (match, null, null);
    }
}
