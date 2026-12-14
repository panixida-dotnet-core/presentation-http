using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    [Flags]
    private enum BlockExits
    {
        None = 0,
        FallThrough = 1,
        LeavesBlock = 2,
        BreaksSwitch = 4
    }

    private static bool ExitsBoundBlock(IOperation operation, Func<IOperation, IOperation> resolve) =>
        (FindBlockExits(operation, resolve, switchExit: null) & BlockExits.FallThrough) == 0;

    private static BlockExits FindBlockExits(IOperation? operation, Func<IOperation, IOperation> resolve, ILabelSymbol? switchExit) => operation switch
    {
        IReturnOperation or IThrowOperation => BlockExits.LeavesBlock,
        IBranchOperation branch => HttpSymbols.Same(branch.Target, switchExit) ? BlockExits.BreaksSwitch : BlockExits.LeavesBlock,
        IBlockOperation block => FindStatementExits(block.Operations, resolve, switchExit),
        IConditionalOperation conditional => BoundBoolean(conditional.Condition, resolve) switch
        {
            { } selected => FindBlockExits(SelectedBranch(conditional, selected), resolve, switchExit),
            _ => FindBlockExits(conditional.WhenTrue, resolve, switchExit) | FindBlockExits(conditional.WhenFalse, resolve, switchExit)
        },
        ISwitchOperation selection => FindSwitchExits(selection, resolve),
        ITryOperation attempt => FindTryExits(attempt, resolve, switchExit),
        _ => BlockExits.FallThrough
    };

    private static BlockExits FindStatementExits(IEnumerable<IOperation> statements, Func<IOperation, IOperation> resolve, ILabelSymbol? switchExit)
    {
        var exits = BlockExits.FallThrough;
        foreach (var statement in statements)
        {
            exits = (exits & ~BlockExits.FallThrough) | FindBlockExits(statement, resolve, switchExit);
            if ((exits & BlockExits.FallThrough) == 0)
            {
                break;
            }
        }

        return exits;
    }

    private static BlockExits FindSwitchExits(ISwitchOperation selection, Func<IOperation, IOperation> resolve)
    {
        var selected = resolve(selection.Value).ConstantValue;
        if (!selected.HasValue)
        {
            return BlockExits.FallThrough;
        }

        var exits = ReachableSwitchLabels(selection, selected, resolve)
            .Where(label => label.Section is not null || label.Guard is null).Select(label => label.Section).Distinct()
            .Aggregate(BlockExits.None, (current, section) => current | (section is null ? BlockExits.FallThrough
                : FindStatementExits(section.Body, resolve, selection.ExitLabel)));
        return (exits & BlockExits.BreaksSwitch) == 0 ? exits : (exits & ~BlockExits.BreaksSwitch) | BlockExits.FallThrough;
    }

    private static BlockExits FindTryExits(ITryOperation attempt, Func<IOperation, IOperation> resolve, ILabelSymbol? switchExit)
    {
        var bodyExits = FindBlockExits(attempt.Body, resolve, switchExit);
        var possibleExits = attempt.Catches.Where(clause => clause.Filter is null || BoundBoolean(clause.Filter, resolve) is not false)
            .Aggregate(bodyExits, (current, clause) => current | FindBlockExits(clause.Handler, resolve, switchExit));
        var finalExits = FindBlockExits(attempt.Finally, resolve, switchExit);
        return (finalExits & ~BlockExits.FallThrough) | ((finalExits & BlockExits.FallThrough) == 0 ? BlockExits.None : possibleExits);
    }
}
