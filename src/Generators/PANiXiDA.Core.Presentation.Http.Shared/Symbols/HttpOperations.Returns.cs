using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<IOperation?> BoundReturnValues(IOperation body, Compilation compilation, Func<IOperation, IOperation> resolve) =>
        ReturnValues(body, compilation, ExecutableNodes(body.Syntax).OfType<GotoStatementSyntax>().Any() ? null : resolve);

    internal static IEnumerable<IOperation?> ReturnValues(IOperation? body, Compilation? reachabilityCompilation,
        Func<IOperation, IOperation>? resolve = null)
    {
        return body switch
        {
            null or IAnonymousFunctionOperation or ILocalFunctionOperation => [],
            IReturnOperation result => reachabilityCompilation is null || IsReachable(result, reachabilityCompilation) ? [result.ReturnedValue] : [],
            IConditionalOperation conditional when BoundCondition(conditional, resolve) is { } selected =>
                ReturnValues(SelectedBranch(conditional, selected), reachabilityCompilation, resolve),
            IBlockOperation block when resolve is not null => BoundBlockReturns(block, reachabilityCompilation, resolve),
            _ => body.ChildOperations.SelectMany(child => ReturnValues(child, reachabilityCompilation, resolve))
        };
    }

    private static IEnumerable<IOperation?> BoundBlockReturns(IBlockOperation block, Compilation? compilation, Func<IOperation, IOperation> resolve)
    {
        foreach (var statement in block.Operations)
        {
            foreach (var returned in ReturnValues(statement, compilation, resolve))
            {
                yield return returned;
            }

            if (ExitsBoundBlock(statement, resolve))
            {
                yield break;
            }
        }
    }

    private static bool ExitsBoundBlock(IOperation? operation, Func<IOperation, IOperation> resolve) => operation switch
    {
        IReturnOperation or IThrowOperation => true,
        IBlockOperation block => block.Operations.Any(statement => ExitsBoundBlock(statement, resolve)),
        IConditionalOperation conditional when BoundCondition(conditional, resolve) is { } selected =>
            ExitsBoundBlock(SelectedBranch(conditional, selected), resolve),
        _ => false
    };

    private static IOperation? SelectedBranch(IConditionalOperation conditional, bool selected) => selected ? conditional.WhenTrue : conditional.WhenFalse;

    private static bool? BoundCondition(IConditionalOperation conditional, Func<IOperation, IOperation>? resolve) =>
        resolve?.Invoke(conditional.Condition).ConstantValue.Value as bool?;

    private static bool IsReachable(IReturnOperation result, Compilation compilation) => result.Syntax is not ReturnStatementSyntax statement
        || compilation.GetSemanticModel(statement.SyntaxTree).AnalyzeControlFlow(statement)!.StartPointIsReachable;
}
