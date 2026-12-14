using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static Optional<object?> BoundConstant(IOperation operand, Func<IOperation, IOperation> resolve)
    {
        var origin = resolve(operand);
        if (origin.ConstantValue.HasValue || origin is not IConversionOperation
            { OperatorMethod: null, Conversion.IsImplicit: true } conversion || !IsValueConversion(conversion))
        {
            return origin.ConstantValue;
        }

        var source = BoundConstant(conversion.Operand, resolve);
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
}
