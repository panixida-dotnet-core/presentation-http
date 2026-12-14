using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static (IMethodSymbol? Method, IOperation? FirstOperand, IOperation? SecondOperand, bool IsLifted) SourceOperator(IOperation? operation) => operation switch
    {
        IConversionOperation conversion => (conversion.OperatorMethod, conversion.Operand, null, IsLiftedConversion(conversion)),
        IUnaryOperation unary => (unary.OperatorMethod, unary.Operand, null, unary.IsLifted),
        IBinaryOperation binary => (binary.OperatorMethod, binary.LeftOperand, binary.RightOperand, binary.IsLifted),
        ICompoundAssignmentOperation compound => (compound.OperatorMethod, compound.Target, compound.Value, compound.IsLifted),
        IIncrementOrDecrementOperation increment => (increment.OperatorMethod, increment.Target, null, increment.IsLifted),
        _ => default
    };

    private static bool IsLiftedConversion(IConversionOperation conversion) => conversion.OperatorMethod is { } method
        && LiftsType(conversion.Operand.Type, method.Parameters[0].Type) && LiftsType(conversion.Type, method.ReturnType);

    private static bool LiftsType(ITypeSymbol? nullable, ITypeSymbol underlying) =>
        nullable is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } type
        && HttpSymbols.Same(type.TypeArguments[0], underlying);

    private static ImmutableArray<IOperation> OperatorOperands(IOperation? operation)
    {
        var (method, first, second, _) = SourceOperator(operation);
        if (method is null)
        {
            return [];
        }

        return second is null ? [first!] : [first!, second];
    }

    private static IMethodSymbol? ShortCircuitTruthOperator(IOperation operation, Compilation compilation) => operation switch
    {
        IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd, OperatorMethod: { } method } =>
            FindTruthOperator(method, WellKnownMemberNames.FalseOperatorName, compilation),
        IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalOr, OperatorMethod: { } method } =>
            FindTruthOperator(method, WellKnownMemberNames.TrueOperatorName, compilation),
        _ => null
    };

    private static IMethodSymbol? FindTruthOperator(IMethodSymbol binary, string name, Compilation compilation)
    {
        var operand = binary.Parameters[0].Type;
        for (INamedTypeSymbol? type = binary.ContainingType; type is not null; type = type.BaseType)
        {
            var candidates = type.GetMembers(name).OfType<IMethodSymbol>().Where(method => method.MethodKind == MethodKind.UserDefinedOperator).ToArray();
            var exact = candidates.FirstOrDefault(method => HttpSymbols.Same(operand, method.Parameters[0].Type));
            var selected = exact ?? HttpSymbols.SingleOrDefaultIfUnique(candidates.Where(method =>
                compilation.ClassifyCommonConversion(operand, method.Parameters[0].Type).IsImplicit));
            if (selected is not null)
            {
                return selected;
            }
        }

        return null;
    }

    private static bool HasNullOperand(IOperation first, IOperation? second, Func<IOperation, IOperation> resolve) =>
        IsNullOperand(first, resolve) || second is not null && IsNullOperand(second, resolve);

    private static bool IsNullOperand(IOperation operand, Func<IOperation, IOperation> resolve) =>
        Unwrap(resolve(operand))!.ConstantValue is { HasValue: true, Value: null };
}
