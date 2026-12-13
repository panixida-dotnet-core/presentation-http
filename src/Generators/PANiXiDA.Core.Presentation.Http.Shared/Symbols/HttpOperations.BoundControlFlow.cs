using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<IOperation?> BoundReturnValues(IOperation body, Compilation compilation, Func<IOperation, IOperation> resolve) =>
        ReturnValues(body, compilation, BoundResolver(body, resolve));

    internal static IEnumerable<IInvocationOperation> BoundInvocations(IOperation body, Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).OfType<IInvocationOperation>().Where(call => !call.IsImplicit);

    private static Func<IOperation, IOperation>? BoundResolver(IOperation body, Func<IOperation, IOperation> resolve) =>
        ExecutableNodes(body.Syntax).OfType<GotoStatementSyntax>().Any() ? null : resolve;

    internal static IEnumerable<IOperation?> ReturnValues(IOperation? body, Compilation? reachabilityCompilation,
        Func<IOperation, IOperation>? resolve = null)
    {
        return body switch
        {
            null or IAnonymousFunctionOperation or ILocalFunctionOperation => [],
            IReturnOperation result => reachabilityCompilation is null || IsReachable(result, reachabilityCompilation) ? [result.ReturnedValue] : [],
            _ => BoundChildren(body, resolve).SelectMany(child => ReturnValues(child, reachabilityCompilation, resolve))
        };
    }

    private static IEnumerable<IOperation> BoundOperations(IOperation operation, Func<IOperation, IOperation>? resolve) =>
        operation is IAnonymousFunctionOperation or ILocalFunctionOperation or INameOfOperation ? []
            : BoundChildren(operation, resolve).SelectMany(child => BoundOperations(child, resolve)).Prepend(operation);

    private static IEnumerable<IOperation> BoundChildren(IOperation operation, Func<IOperation, IOperation>? resolve) => operation switch
    {
        IConditionalOperation conditional when BoundBoolean(conditional.Condition, resolve) is { } selected =>
            new[] { conditional.Condition, SelectedBranch(conditional, selected) }.OfType<IOperation>(),
        IWhileLoopOperation { ConditionIsTop: true, Condition: { } condition } when BoundBoolean(condition, resolve) is false => [condition],
        IForLoopOperation { Condition: { } condition } loop when BoundBoolean(condition, resolve) is false => [.. loop.Before, condition],
        ISwitchOperation selection when resolve is not null => BoundSwitchChildren(selection, resolve),
        ISwitchExpressionOperation selection when resolve is not null => BoundSwitchExpressionChildren(selection, resolve),
        IBlockOperation block when resolve is not null => BoundStatements(block.Operations, resolve),
        _ => operation.ChildOperations
    };

    private static IEnumerable<IOperation> BoundStatements(IEnumerable<IOperation> statements, Func<IOperation, IOperation> resolve)
    {
        foreach (var statement in statements)
        {
            yield return statement;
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
        IConditionalOperation conditional => BoundBoolean(conditional.Condition, resolve) switch
        {
            { } selected => ExitsBoundBlock(SelectedBranch(conditional, selected), resolve),
            _ => ExitsBoundBlock(conditional.WhenTrue, resolve) && ExitsBoundBlock(conditional.WhenFalse, resolve)
        },
        _ => false
    };

    private static IOperation? SelectedBranch(IConditionalOperation conditional, bool selected) => selected ? conditional.WhenTrue : conditional.WhenFalse;

    internal static bool? BoundBoolean(IOperation condition, Func<IOperation, IOperation>? resolve) => resolve?.Invoke(condition) switch
    {
        { ConstantValue.Value: bool value } => value,
        IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null } negation => !BoundBoolean(negation.Operand, resolve),
        _ => null
    };

    private static bool IsReachable(IReturnOperation result, Compilation compilation) => result.Syntax is not ReturnStatementSyntax statement
        || compilation.GetSemanticModel(statement.SyntaxTree).AnalyzeControlFlow(statement).StartPointIsReachable;
}
