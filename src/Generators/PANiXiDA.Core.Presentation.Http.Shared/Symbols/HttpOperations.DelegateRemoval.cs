using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static (IOperation Operation, TScope Scope)[]? RemoveDelegateOperands<TScope>(
        (IOperation Operation, TScope Scope)[] operands, (IOperation Operation, TScope Scope) remove,
        Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve,
        CancellationToken cancellationToken, bool removeAll = false)
    {
        var removed = FlattenDelegateOperands(remove, resolve, cancellationToken).ToArray();
        var remaining = operands.SelectMany(operand => FlattenDelegateOperands(operand, resolve, cancellationToken)).ToList();
        if (removed.Length == 0)
        {
            return [.. remaining];
        }

        var index = remaining.Count - removed.Length;
        while (index >= 0)
        {
            var match = MatchesDelegateSequence(remaining, removed, index, resolve);
            if (match is null)
            {
                return null;
            }

            if (!match.Value)
            {
                index--;
                continue;
            }

            remaining.RemoveRange(index, removed.Length);
            if (!removeAll)
            {
                break;
            }

            index = remaining.Count - removed.Length;
        }

        return [.. remaining];
    }

    private static IEnumerable<(IOperation Operation, TScope Scope)> FlattenDelegateOperands<TScope>(
        (IOperation Operation, TScope Scope) operand, Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve,
        CancellationToken cancellationToken)
    {
        var (operation, scope) = resolve(operand.Operation, operand.Scope);
        if (operation.ConstantValue is { HasValue: true, Value: null })
        {
            return [];
        }

        var parts = CombinedDelegateOperands(operation, scope, resolve, cancellationToken);
        return parts is null ? [operand] : parts.SelectMany(part => FlattenDelegateOperands(part, resolve, cancellationToken));
    }

    private static bool? MatchesDelegateSequence<TScope>(List<(IOperation Operation, TScope Scope)> source,
        (IOperation Operation, TScope Scope)[] removal, int start, Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve)
    {
        var comparisons = removal.Select((target, index) =>
        {
            var (operation, scope) = source[start + index];
            return SameDelegateTarget(resolve(operation, scope), resolve(target.Operation, target.Scope));
        }).ToArray();
        if (comparisons.Contains(false))
        {
            return false;
        }

        return comparisons.Contains(null) ? null : true;
    }

    private static bool? SameDelegateTarget<TScope>((IOperation Operation, TScope Scope) left, (IOperation Operation, TScope Scope) right)
    {
        var leftValue = left.Operation;
        var rightValue = right.Operation;
        if (leftValue is IAnonymousFunctionOperation && rightValue is IAnonymousFunctionOperation)
        {
            return SameDelegateOrigin(left, right, differentSyntax: false);
        }

        if (leftValue is IMethodReferenceOperation leftMethod && rightValue is IMethodReferenceOperation rightMethod)
        {
            return leftMethod.Method.IsStatic && rightMethod.Method.IsStatic ? HttpSymbols.Same(leftMethod.Method, rightMethod.Method)
                : SameDelegateOrigin(left, right, differentSyntax: null);
        }

        return leftValue is IAnonymousFunctionOperation && rightValue is IMethodReferenceOperation
            || leftValue is IMethodReferenceOperation && rightValue is IAnonymousFunctionOperation ? false : null;
    }

    private static bool? SameDelegateOrigin<TScope>((IOperation Operation, TScope Scope) left,
        (IOperation Operation, TScope Scope) right, bool? differentSyntax)
    {
        if (!SameSyntax(left.Operation, right.Operation))
        {
            return differentSyntax;
        }

        return EqualityComparer<TScope>.Default.Equals(left.Scope, right.Scope) ? true : null;
    }
}
