using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static bool SkipsLoopTail(ILoopOperation loop, Func<IOperation, IOperation> resolve) =>
        ExitsBoundBlock(loop.Body, resolve) && !HasBoundContinue(loop.Body, loop.ContinueLabel, resolve);

    private static bool HasBoundContinue(IOperation operation, ILabelSymbol target, Func<IOperation, IOperation> resolve) => operation switch
    {
        ILoopOperation or IAnonymousFunctionOperation or ILocalFunctionOperation => false,
        IBranchOperation branch => HttpSymbols.Same(branch.Target, target),
        _ => BoundChildren(operation, resolve).Any(child => HasBoundContinue(child, target, resolve))
    };
}
