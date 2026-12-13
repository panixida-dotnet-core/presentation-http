using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IOperation[]? RemoveDelegateOperands(IOperation[] operands, IOperation remove, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken, bool removeAll = false)
    {
        var removed = FlattenDelegateOperands(remove, resolve, cancellationToken).ToArray();
        var remaining = operands.SelectMany(operand => FlattenDelegateOperands(operand, resolve, cancellationToken)).ToList();
        if (removed.Length == 0)
        {
            return [.. remaining];
        }

        for (var index = remaining.Count - removed.Length; index >= 0; index--)
        {
            var match = MatchesDelegateSequence(remaining, removed, index, cancellationToken);
            if (match is null)
            {
                return null;
            }

            if (match.Value)
            {
                remaining.RemoveRange(index, removed.Length);
                if (!removeAll)
                {
                    break;
                }

                index = remaining.Count - removed.Length + 1;
            }
        }

        return [.. remaining];
    }

    private static IEnumerable<IOperation> FlattenDelegateOperands(IOperation operand, Func<IOperation, IOperation> resolve,
        CancellationToken cancellationToken)
    {
        var effective = resolve(operand);
        if (effective.ConstantValue is { HasValue: true, Value: null })
        {
            return [];
        }

        var parts = CombinedDelegateOperands(effective, resolve, cancellationToken);
        return parts is null ? [operand] : parts.SelectMany(part => FlattenDelegateOperands(part, resolve, cancellationToken));
    }

    private static bool? MatchesDelegateSequence(List<IOperation> source, IOperation[] removal, int start, CancellationToken cancellationToken)
    {
        var comparisons = removal.Select((target, index) => SameDelegateTarget(source[start + index], target, cancellationToken)).ToArray();
        if (comparisons.Contains(false))
        {
            return false;
        }

        return comparisons.Contains(null) ? null : true;
    }

    private static bool? SameDelegateTarget(IOperation left, IOperation right, CancellationToken cancellationToken)
    {
        var leftValue = ResolveLocalValue(left, cancellationToken);
        var rightValue = ResolveLocalValue(right, cancellationToken);
        return (leftValue, rightValue) switch
        {
            (IAnonymousFunctionOperation first, IAnonymousFunctionOperation second) => SameSyntax(first, second),
            (IMethodReferenceOperation { Method.IsStatic: true } first, IMethodReferenceOperation { Method.IsStatic: true } second) =>
                HttpSymbols.Same(first.Method, second.Method),
            (IAnonymousFunctionOperation, IMethodReferenceOperation) or (IMethodReferenceOperation, IAnonymousFunctionOperation) => false,
            _ => null
        };
    }
}
