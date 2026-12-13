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

    internal static IOperation[] DelegateCoalesceOperands(ICoalesceOperation coalesce, IOperation? resolved) => resolved switch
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

    internal static int LastDelegateOperand(IOperation[] operands, Func<IOperation, IOperation> resolve) =>
        Array.FindLastIndex(operands, operand => resolve(operand).ConstantValue is not { HasValue: true, Value: null });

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
