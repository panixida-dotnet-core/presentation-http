using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<ISwitchExpressionArmOperation> ReachableSwitchArms(ISwitchExpressionOperation selection,
        Func<IOperation, IOperation> resolve) => ReachableSwitchExpressionParts(selection, resolve).OfType<ISwitchExpressionArmOperation>();

    internal static Optional<ISwitchCaseOperation?> SelectedConstantSwitchSection(ISwitchOperation selection, Func<IOperation, IOperation> resolve)
    {
        var value = BoundSwitchConstant(selection.Value, resolve);
        if (!value.HasValue && BoundBoolean(selection.Value, resolve) is { } boolean)
        {
            value = new Optional<object?>(boolean);
        }

        return value.HasValue ? new Optional<ISwitchCaseOperation?>(ReachableSwitchLabels(selection, value, resolve).First().Section) : default;
    }

    private static IEnumerable<IOperation> BoundSwitchExpressionChildren(ISwitchExpressionOperation selection,
        Func<IOperation, IOperation> resolve) => ReachableSwitchExpressionParts(selection, resolve).Prepend(selection.Value);

    private static IEnumerable<IOperation> ReachableSwitchExpressionParts(ISwitchExpressionOperation selection, Func<IOperation, IOperation> resolve)
    {
        var selected = BoundSwitchConstant(selection.Value, resolve);
        foreach (var arm in selection.Arms)
        {
            var match = SwitchPatternMatches(arm.Pattern, selected);
            if (match == false)
            {
                continue;
            }

            var guard = arm.Guard is null ? true : BoundBoolean(arm.Guard, resolve);
            if (guard == false)
            {
                yield return arm.Guard!;
                continue;
            }

            yield return arm;
            if (guard == true && match == true)
            {
                yield break;
            }
        }
    }

    private static bool? SwitchPatternMatches(IPatternOperation pattern, Optional<object?> selected) => pattern switch
    {
        IDiscardPatternOperation => true,
        IConstantPatternOperation constant when selected.HasValue => Equals(selected.Value, constant.Value.ConstantValue.Value),
        _ => null
    };

    private static IEnumerable<IOperation> BoundSwitchChildren(ISwitchOperation selection, Func<IOperation, IOperation> resolve)
    {
        var selected = BoundSwitchConstant(selection.Value, resolve);
        return selected.HasValue ? BoundSwitchStatements(selection, selected, resolve).Prepend(selection.Value) : selection.ChildOperations;
    }

    private static Optional<object?> BoundSwitchConstant(IOperation operand, Func<IOperation, IOperation> resolve)
    {
        var origin = resolve(operand);
        if (origin.ConstantValue.HasValue || origin is not IConversionOperation
            { OperatorMethod: null, Conversion.IsImplicit: true } conversion || !IsValueConversion(conversion))
        {
            return origin.ConstantValue;
        }

        var source = BoundSwitchConstant(conversion.Operand, resolve);
        var type = NullableUnderlyingType(conversion.Type!);
        if (source is not { HasValue: true, Value: { } value } || HttpSymbols.Same(type, conversion.Operand.Type))
        {
            return source;
        }

        var numericType = type is INamedTypeSymbol { EnumUnderlyingType: { } underlying } ? underlying : type;
        if (numericType.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr)
        {
            return default;
        }

        var target = Type.GetType($"System.{numericType.MetadataName}", throwOnError: true)!;
        return new Optional<object?>(Convert.ChangeType(value is char character ? (ushort)character : value, target, CultureInfo.InvariantCulture));
    }

    private static bool IsValueConversion(IConversionOperation conversion) =>
        conversion.Conversion.IsNumeric || conversion.Conversion.IsNullable || NullableUnderlyingType(conversion.Type!).TypeKind == TypeKind.Enum;

    private static ITypeSymbol NullableUnderlyingType(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : type;

    private static IEnumerable<IOperation> BoundSwitchStatements(ISwitchOperation selection, Optional<object?> selected,
        Func<IOperation, IOperation> resolve)
    {
        var included = new HashSet<ISwitchCaseOperation>();
        foreach (var (section, guard) in ReachableSwitchLabels(selection, selected, resolve))
        {
            if (guard is not null)
            {
                yield return guard;
            }

            if (section is not null && included.Add(section))
            {
                foreach (var statement in BoundStatements(section.Body, resolve))
                {
                    yield return statement;
                }
            }
        }
    }

    private static IEnumerable<(ISwitchCaseOperation? Section, IOperation? Guard)> ReachableSwitchLabels(ISwitchOperation selection,
        Optional<object?> selected, Func<IOperation, IOperation> resolve)
    {
        ISwitchCaseOperation? fallback = null;
        var labels = selection.Cases.SelectMany(section => section.Clauses.Select(clause => (section, clause)));
        foreach (var (section, clause) in labels)
        {
            if (clause is IDefaultCaseClauseOperation)
            {
                fallback = section;
                continue;
            }

            var (match, guard) = MatchSwitchLabel(clause, selected);
            if (match == false)
            {
                continue;
            }

            var selectedGuard = guard is null ? true : BoundBoolean(guard, resolve);
            yield return (selectedGuard == false ? null : section, guard);
            if (match == true && selectedGuard == true)
            {
                yield break;
            }
        }

        yield return (fallback, null);
    }

    private static (bool? Match, IOperation? Guard) MatchSwitchLabel(ICaseClauseOperation clause, Optional<object?> selected) =>
        clause is IPatternCaseClauseOperation pattern ? (SwitchPatternMatches(pattern.Pattern, selected), pattern.Guard)
            : (Equals(((ISingleValueCaseClauseOperation)clause).Value.ConstantValue.Value, selected.Value), null);
}
