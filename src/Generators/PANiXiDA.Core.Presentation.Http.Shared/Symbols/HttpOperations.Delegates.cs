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
            IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.TypeKind: TypeKind.Delegate } combined =>
                [combined.LeftOperand, combined.RightOperand],
            IInvocationOperation call when call.TargetMethod.ContainingType.SpecialType == SpecialType.System_Delegate
                && call.TargetMethod.Name == nameof(Delegate.Combine) => FrameworkDelegateOperands(call, resolve),
            ILocalReferenceOperation local => DelegateLocalOperands(local, cancellationToken),
            _ => null
        };
    }

    internal static int LastDelegateOperand(IOperation[] operands, Func<IOperation, bool> isNull) =>
        Array.FindLastIndex(operands, operand => !isNull(operand));

    internal static bool IsDefinitelyNull<TScope>(IOperation operation, TScope scope,
        Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve)
    {
        var (value, declaration) = resolve(operation, scope);
        return value switch
        {
            { ConstantValue: { HasValue: true, Value: null } } => true,
            ICoalesceOperation coalesce => IsDefinitelyNull(coalesce.Value, declaration, resolve)
                && IsDefinitelyNull(coalesce.WhenNull, declaration, resolve),
            IConditionalOperation conditional when resolve(conditional.Condition, declaration).Operation.ConstantValue
                is { HasValue: true, Value: bool selected } =>
                IsDefinitelyNull(selected ? conditional.WhenTrue : conditional.WhenFalse!, declaration, resolve),
            IConditionalOperation conditional => IsDefinitelyNull(conditional.WhenTrue, declaration, resolve)
                && IsDefinitelyNull(conditional.WhenFalse!, declaration, resolve),
            ISwitchExpressionOperation selection => selection.Arms.All(arm => IsDefinitelyNull(arm.Value, declaration, resolve)),
            _ => false
        };
    }

    private static IOperation[] FrameworkDelegateOperands(IInvocationOperation call, Func<IOperation, IOperation> resolve)
    {
        var arguments = call.Arguments.OrderBy(argument => argument.Parameter!.Ordinal).Select(argument => argument.Value);
        return call.TargetMethod.Parameters.Length == 2 ? [.. arguments]
            : [.. arguments.SelectMany(argument => DelegateCollectionElements(resolve(argument)))];
    }

    private static IEnumerable<IOperation> DelegateCollectionElements(IOperation collection) => collection switch
    {
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
        ICollectionExpressionOperation expression => expression.Elements,
        IConversionOperation { OperatorMethod: null } conversion => DelegateCollectionElements(conversion.Operand),
        _ => []
    };
}
