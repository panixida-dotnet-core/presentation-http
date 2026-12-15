using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<IOperation?> BoundReturnValues(IOperation body, Compilation compilation, Func<IOperation, IOperation> resolve) =>
        ReturnValues(body, compilation, BoundResolver(body, resolve));

    internal static IEnumerable<IInvocationOperation> BoundInvocations(IOperation body, Func<IOperation, IOperation>? resolve = null) =>
        BoundOperations(body, resolve is not null ? BoundResolver(body, resolve) : null).OfType<IInvocationOperation>().Where(call => !call.IsImplicit);

    internal static IEnumerable<IDelegateCreationOperation> BoundDelegateCreations(IOperation body, Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).OfType<IDelegateCreationOperation>();

    internal static IEnumerable<IObjectCreationOperation> BoundObjectCreations(IOperation body, Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).OfType<IObjectCreationOperation>();

    internal static IEnumerable<(IOperation Operation, IMethodSymbol Method, bool AwaitsResult)> BoundCalls(IOperation body, Compilation compilation,
        Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).SelectMany(operation => SourceCalls(operation, compilation, resolve));

    internal static IEnumerable<IThrowOperation> BoundThrows(IOperation body, Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).OfType<IThrowOperation>();

    internal static IEnumerable<IOperation> BoundTaskObservations(IOperation body, Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).Where(operation => operation is IAwaitOperation or IInvocationOperation or IPropertyReferenceOperation);

    internal static IEnumerable<SyntaxNode> BoundSuspensions(IOperation body, Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).Select(operation => operation.Syntax).Where(IsSuspension);

    internal static bool IsBoundReachable(IOperation body, SyntaxNode site, Func<IOperation, IOperation> resolve) =>
        BoundOperations(body, BoundResolver(body, resolve)).Any(operation => site.Span.Contains(operation.Syntax.Span));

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

    private static IEnumerable<IOperation> BoundChildren(IOperation operation, Func<IOperation, IOperation>? resolve)
    {
        if (resolve is null)
        {
            return operation.ChildOperations;
        }

        return operation switch
        {
            IConditionalOperation conditional when BoundBoolean(conditional.Condition, resolve) is { } selected =>
                new[] { conditional.Condition, SelectedBranch(conditional, selected) }.OfType<IOperation>(),
            IBinaryOperation binary when ShortCircuitValue(binary, resolve).HasValue || UserDefinedShortCircuits(binary) => [binary.LeftOperand],
            ICoalesceOperation coalesce when resolve(coalesce.Value).ConstantValue is { HasValue: true, Value: { } } => [coalesce.Value],
            IConditionalAccessOperation access when resolve(access.Operation).ConstantValue is { HasValue: true, Value: null } => [access.Operation],
            ICatchClauseOperation { Filter: { } filter } when BoundBoolean(filter, resolve) is false => [filter],
            IWhileLoopOperation { ConditionIsTop: true, Condition: { } condition } when BoundBoolean(condition, resolve) is false => [condition],
            IWhileLoopOperation { ConditionIsTop: false } loop when SkipsLoopTail(loop, resolve) => [loop.Body],
            IForLoopOperation { Condition: { } condition } loop when BoundBoolean(condition, resolve) is false => [.. loop.Before, condition],
            IForLoopOperation loop when SkipsLoopTail(loop, resolve) => [.. loop.Before, .. new[] { loop.Condition, loop.Body }.OfType<IOperation>()],
            IForEachLoopOperation { IsAsynchronous: false } loop when IsEmptyEnumeration(Unwrap(resolve(loop.Collection))!, resolve) =>
                [loop.Collection],
            ISwitchOperation selection => BoundSwitchChildren(selection, resolve),
            ISwitchExpressionOperation selection => BoundSwitchExpressionChildren(selection, resolve),
            IBlockOperation block => BoundStatements(block.Operations, resolve),
            _ => operation.ChildOperations
        };
    }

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

    private static IOperation? SelectedBranch(IConditionalOperation conditional, bool selected) => selected ? conditional.WhenTrue : conditional.WhenFalse;

    internal static bool? BoundBoolean(IOperation? condition, Func<IOperation, IOperation> resolve, bool requireKnownEvaluation = false)
    {
        if (condition is null)
        {
            return null;
        }

        return resolve(condition) switch
        {
            { ConstantValue.Value: bool value } => value,
            IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null } negation =>
                !BoundBoolean(negation.Operand, resolve, requireKnownEvaluation),
            IBinaryOperation { OperatorMethod: null } binary => BoundBinaryBoolean(binary, resolve, requireKnownEvaluation),
            _ => null
        };
    }

    private static bool? BoundBinaryBoolean(IBinaryOperation binary, Func<IOperation, IOperation> resolve, bool requireKnownEvaluation)
    {
        var boolean = binary.SemanticModel!.Compilation.GetSpecialType(SpecialType.System_Boolean);
        if (!HttpSymbols.Same(binary.Type, boolean))
        {
            return null;
        }

        return binary.OperatorKind switch
        {
            BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr => BoundConditionalBoolean(binary, resolve, requireKnownEvaluation),
            BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals when HttpSymbols.Same(binary.LeftOperand.Type, boolean) =>
                BoundBooleanComparison(binary, resolve, requireKnownEvaluation),
            _ => null
        };
    }

    private static bool? BoundBooleanComparison(IBinaryOperation comparison, Func<IOperation, IOperation> resolve, bool requireKnownEvaluation)
    {
        var left = BoundBoolean(comparison.LeftOperand, resolve, requireKnownEvaluation);
        var right = BoundBoolean(comparison.RightOperand, resolve, requireKnownEvaluation);
        return left.HasValue && right.HasValue ? (left == right) == (comparison.OperatorKind == BinaryOperatorKind.Equals) : null;
    }

    private static bool? BoundConditionalBoolean(IBinaryOperation binary, Func<IOperation, IOperation> resolve, bool requireKnownEvaluation)
    {
        var shortCircuit = binary.OperatorKind == BinaryOperatorKind.ConditionalOr;
        var left = BoundBoolean(binary.LeftOperand, resolve, requireKnownEvaluation);
        if (left == shortCircuit || requireKnownEvaluation && left is null)
        {
            return left;
        }

        var right = BoundBoolean(binary.RightOperand, resolve, requireKnownEvaluation);
        return left.HasValue || right == shortCircuit ? right : null;
    }

    private static bool? ShortCircuitValue(IBinaryOperation binary, Func<IOperation, IOperation> resolve) =>
        binary is { OperatorMethod: null, OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr }
        && BoundBoolean(binary.LeftOperand, resolve) is { } left && left == (binary.OperatorKind == BinaryOperatorKind.ConditionalOr)
            ? left : null;

    private static bool UserDefinedShortCircuits(IBinaryOperation binary)
    {
        var compilation = binary.SemanticModel!.Compilation;
        return ReturnsOnlyBoolean(ShortCircuitTruthOperator(binary, compilation), compilation, value: true);
    }

    private static bool ReturnsOnlyBoolean(IMethodSymbol? method, Compilation compilation, bool value, bool awaitsResult = false)
    {
        if (method is null || !CanInspectImplementation(method, compilation))
        {
            return false;
        }

        var returns = MethodBodies(method, compilation, CancellationToken.None).SelectMany(body => ReturnValues(body, compilation))
            .OfType<IOperation>().ToArray();
        var unwrapResult = awaitsResult && !method.IsAsync;
        return returns.Length > 0 && returns.All(result =>
            (unwrapResult ? FrameworkTaskResult(Unwrap(result)!, compilation) : result)?.ConstantValue.Value is bool constant && constant == value);
    }

    private static bool IsReachable(IReturnOperation result, Compilation compilation) => result.Syntax is not ReturnStatementSyntax statement
        || compilation.GetSemanticModel(statement.SyntaxTree).AnalyzeControlFlow(statement).StartPointIsReachable;
}
