using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    [Flags]
    private enum BlockExit
    {
        None = 0,
        FallThrough = 1,
        LeavesBlock = 2,
        BreaksSwitch = 4
    }

    private static bool ExitsBoundBlock(IOperation operation, Func<IOperation, IOperation> resolve) =>
        (FindBlockExits(operation, resolve, switchExit: null) & BlockExit.FallThrough) == 0;

    private static BlockExit FindBlockExits(IOperation? operation, Func<IOperation, IOperation> resolve, ILabelSymbol? switchExit) => operation switch
    {
        IReturnOperation or IThrowOperation => BlockExit.LeavesBlock,
        IBranchOperation branch => HttpSymbols.Same(branch.Target, switchExit) ? BlockExit.BreaksSwitch : BlockExit.LeavesBlock,
        IBlockOperation block => FindStatementExits(block.Operations, resolve, switchExit),
        IConditionalOperation conditional => BoundBoolean(conditional.Condition, resolve) switch
        {
            { } selected => FindBlockExits(SelectedBranch(conditional, selected), resolve, switchExit),
            _ => FindBlockExits(conditional.WhenTrue, resolve, switchExit) | FindBlockExits(conditional.WhenFalse, resolve, switchExit)
        },
        ISwitchOperation selection => FindSwitchExits(selection, resolve),
        ITryOperation attempt => FindTryExits(attempt, resolve, switchExit),
        _ => BlockExit.FallThrough
    };

    private static BlockExit FindStatementExits(IEnumerable<IOperation> statements, Func<IOperation, IOperation> resolve, ILabelSymbol? switchExit)
    {
        var exits = BlockExit.FallThrough;
        foreach (var statement in statements)
        {
            exits = (exits & ~BlockExit.FallThrough) | FindBlockExits(statement, resolve, switchExit);
            if ((exits & BlockExit.FallThrough) == 0)
            {
                break;
            }
        }

        return exits;
    }

    private static BlockExit FindSwitchExits(ISwitchOperation selection, Func<IOperation, IOperation> resolve)
    {
        var selected = resolve(selection.Value).ConstantValue;
        if (!selected.HasValue)
        {
            return BlockExit.FallThrough;
        }

        var exits = ReachableSwitchLabels(selection, selected, resolve)
            .Where(label => label.Section is not null || label.Guard is null).Select(label => label.Section).Distinct()
            .Aggregate(BlockExit.None, (current, section) => current | (section is null ? BlockExit.FallThrough
                : FindStatementExits(section.Body, resolve, selection.ExitLabel)));
        return (exits & BlockExit.BreaksSwitch) == 0 ? exits : (exits & ~BlockExit.BreaksSwitch) | BlockExit.FallThrough;
    }

    private static BlockExit FindTryExits(ITryOperation attempt, Func<IOperation, IOperation> resolve, ILabelSymbol? switchExit)
    {
        var bodyExits = FindBlockExits(attempt.Body, resolve, switchExit);
        var possibleExits = attempt.Catches.Where(clause => clause.Filter is null || BoundBoolean(clause.Filter, resolve) is not false)
            .Aggregate(bodyExits, (current, clause) => current | FindBlockExits(clause.Handler, resolve, switchExit));
        var finalExits = FindBlockExits(attempt.Finally, resolve, switchExit);
        return (finalExits & ~BlockExit.FallThrough) | ((finalExits & BlockExit.FallThrough) == 0 ? BlockExit.None : possibleExits);
    }
}
