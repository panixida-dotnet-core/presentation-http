using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IOperation DelegateReceiver(IInvocationOperation invocation)
    {
        var receiver = invocation.Instance!;
        if (receiver is not IConditionalAccessInstanceOperation)
        {
            return receiver;
        }

        var operation = invocation.Parent;
        while (operation is not IConditionalAccessOperation)
        {
            operation = operation!.Parent;
        }

        return ((IConditionalAccessOperation)operation).Operation;
    }

    internal static IOperation[] CoalesceOperands(ICoalesceOperation coalesce, IOperation? resolved) => resolved switch
    {
        { ConstantValue: { HasValue: true, Value: null } } => [coalesce.WhenNull],
        IAnonymousFunctionOperation or IMethodReferenceOperation => [coalesce.Value],
        _ => [coalesce.Value, coalesce.WhenNull]
    };

    internal static IOperation[]? CombinedDelegateOperands(IOperation? operation, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken)
    {
        return operation switch
        {
            IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null, Type.TypeKind: TypeKind.Delegate } combined =>
                [combined.LeftOperand, combined.RightOperand],
            IBinaryOperation { OperatorKind: BinaryOperatorKind.Subtract, OperatorMethod: null, Type.TypeKind: TypeKind.Delegate } removal =>
                RemoveDelegateOperands([removal.LeftOperand], removal.RightOperand, resolve, cancellationToken),
            IInvocationOperation call when call.TargetMethod.ContainingType.SpecialType == SpecialType.System_Delegate =>
                FrameworkDelegateOperands(call, resolve, cancellationToken),
            ILocalReferenceOperation local => DelegateLocalOperands(local, resolve, cancellationToken),
            _ => null
        };
    }

    internal static int LastDelegateOperand(IOperation[] operands, Func<IOperation, bool> isNull) =>
        Array.FindLastIndex(operands, operand => !isNull(operand));

    internal static bool IsDefinitelyNull<TScope>(IOperation operation, TScope scope,
        Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve, CancellationToken cancellationToken)
    {
        var (value, declaration) = resolve(operation, scope);
        return value switch
        {
            { ConstantValue: { HasValue: true, Value: null } } => true,
            ICoalesceOperation coalesce => IsDefinitelyNull(coalesce.Value, declaration, resolve, cancellationToken)
                && IsDefinitelyNull(coalesce.WhenNull, declaration, resolve, cancellationToken),
            IConditionalOperation conditional when resolve(conditional.Condition, declaration).Operation.ConstantValue
                is { HasValue: true, Value: bool selected } =>
                IsDefinitelyNull(selected ? conditional.WhenTrue : conditional.WhenFalse!, declaration, resolve, cancellationToken),
            IConditionalOperation conditional => IsDefinitelyNull(conditional.WhenTrue, declaration, resolve, cancellationToken)
                && IsDefinitelyNull(conditional.WhenFalse!, declaration, resolve, cancellationToken),
            ISwitchExpressionOperation selection => selection.Arms.All(arm =>
                IsDefinitelyNull(arm.Value, declaration, resolve, cancellationToken)),
            _ => CombinedDelegateOperands(value, operand => resolve(operand, declaration).Operation, cancellationToken) is { Length: 0 }
        };
    }

    private static IOperation[]? FrameworkDelegateOperands(IInvocationOperation call, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken)
    {
        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value).ToArray();
        return call.TargetMethod.Name switch
        {
            nameof(Delegate.Combine) when arguments.Length == 2 => arguments,
            nameof(Delegate.Combine) => DelegateCollectionElements(resolve(arguments[0])),
            nameof(Delegate.Remove) => RemoveDelegateOperands([arguments[0]], arguments[1], resolve, cancellationToken),
            nameof(Delegate.RemoveAll) => RemoveDelegateOperands([arguments[0]], arguments[1], resolve, cancellationToken, removeAll: true),
            _ => null
        };
    }

    private static IOperation[]? DelegateCollectionElements(IOperation collection) => collection switch
    {
        IArrayCreationOperation { Initializer: { } initializer } => [.. initializer.ElementValues],
        ICollectionExpressionOperation expression => [.. expression.Elements],
        IConversionOperation { OperatorMethod: null } conversion => DelegateCollectionElements(conversion.Operand),
        { ConstantValue: { HasValue: true, Value: null } } => [],
        _ => null
    };
}
