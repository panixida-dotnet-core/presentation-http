using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static (IMethodSymbol? Method, IOperation? FirstOperand, IOperation? SecondOperand, bool IsLifted) SourceOperator(IOperation? operation) => operation switch
    {
        IConversionOperation conversion => (conversion.OperatorMethod, conversion.Operand, null, false),
        IUnaryOperation unary => (unary.OperatorMethod, unary.Operand, null, unary.IsLifted),
        IBinaryOperation binary => (binary.OperatorMethod, binary.LeftOperand, binary.RightOperand, binary.IsLifted),
        ICompoundAssignmentOperation compound => (compound.OperatorMethod, compound.Target, compound.Value, compound.IsLifted),
        IIncrementOrDecrementOperation increment => (increment.OperatorMethod, increment.Target, null, increment.IsLifted),
        _ => default
    };

    private static ImmutableArray<IOperation> OperatorOperands(IOperation? operation)
    {
        var (method, first, second, _) = SourceOperator(operation);
        if (method is null)
        {
            return [];
        }

        return second is null ? [first!] : [first!, second];
    }

    private static bool HasNullOperand(IOperation first, IOperation? second, Func<IOperation, IOperation> resolve) =>
        IsNullOperand(first, resolve) || second is not null && IsNullOperand(second, resolve);

    private static bool IsNullOperand(IOperation operand, Func<IOperation, IOperation> resolve) =>
        Unwrap(resolve(operand))!.ConstantValue is { HasValue: true, Value: null };
}
