using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<(IOperation Operation, IMethodSymbol Method)> EnumerationElementCalls(IForEachLoopOperation loop, ForEachStatementInfo info,
        INamedTypeSymbol? enumeratorType, Func<IOperation, IOperation> resolve)
    {
        var current = EnumerationImplementation(info.CurrentProperty?.GetMethod, enumeratorType);
        var conversion = info.ElementConversion.MethodSymbol;
        if (conversion is not null && LiftedConversionHasOnlyNullElements(loop, info.ElementType, conversion, resolve))
        {
            conversion = null;
        }

        var deconstruction = loop.Syntax is ForEachVariableStatementSyntax variable
            ? DeconstructMethods(loop.SemanticModel!.GetDeconstructionInfo(variable), includeConversions: true) : [];
        return new[] { current, info.CurrentConversion.MethodSymbol }.OfType<IMethodSymbol>().Concat(deconstruction).Select(method => (loop.Collection, method))
            .Concat(new[] { conversion }.OfType<IMethodSymbol>().Select(method => (loop.LoopControlVariable, method)));
    }

    private static bool LiftedConversionHasOnlyNullElements(IForEachLoopOperation loop, ITypeSymbol? elementType, IMethodSymbol conversion,
        Func<IOperation, IOperation> resolve) => Unwrap(loop.Collection) is IArrayCreationOperation array
        && LiftsType(elementType, conversion.Parameters[0].Type)
        && loop.Locals.Any(variable => LiftsType(variable.Type, conversion.ReturnType))
        && (array.Initializer is null || array.Initializer.ElementValues.All(value => IsNullOperand(value, resolve)));

    private static bool LiftsType(ITypeSymbol? nullable, ITypeSymbol underlying) =>
        nullable is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } type
        && HttpSymbols.Same(type.TypeArguments[0], underlying);

    private static IEnumerable<IOperation> EnumerationElementValues(IForEachLoopOperation loop)
    {
        if (Unwrap(loop.Collection) is not IArrayCreationOperation { Initializer.ElementValues: { IsEmpty: false } elements })
        {
            return [];
        }

        var first = elements[0];
        return elements.Length == 1 || first.ConstantValue.HasValue && elements.Skip(1).All(element => Equals(element.ConstantValue, first.ConstantValue))
            ? [first] : [];
    }
}
