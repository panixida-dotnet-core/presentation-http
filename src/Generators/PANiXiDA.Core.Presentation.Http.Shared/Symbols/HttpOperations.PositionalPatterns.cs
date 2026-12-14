using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IOperation? PatternInput(IPatternOperation pattern) => pattern.Parent switch
    {
        IIsPatternOperation match => match.Value,
        IPatternCaseClauseOperation clause => ((ISwitchOperation)clause.Parent!.Parent!).Value,
        ISwitchExpressionArmOperation arm => ((ISwitchExpressionOperation)arm.Parent!).Value,
        _ => null
    };

    private static IEnumerable<IMethodSymbol> PositionalPatternMethods(IRecursivePatternOperation pattern, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        if (pattern.DeconstructSymbol is not IMethodSymbol method || pattern.DeconstructionSubpatterns.All(element => element is IDiscardPatternOperation))
        {
            return [];
        }

        if (PatternInput(pattern) is { } input && CannotMatchPositionalPattern(Unwrap(resolve(input))!, pattern, compilation))
        {
            return [];
        }

        return [method.ReducedFrom ?? method];
    }

    private static bool CannotMatchPositionalPattern(IOperation input, IRecursivePatternOperation pattern, Compilation compilation)
    {
        while (input is IConversionOperation { OperatorMethod: null } conversion
            && (conversion.Conversion.IsIdentity || conversion.Conversion.IsReference))
        {
            input = conversion.Operand;
        }

        return input.ConstantValue is { HasValue: true, Value: null }
            || input is IObjectCreationOperation && !compilation.ClassifyCommonConversion(input.Type!, pattern.NarrowedType).IsImplicit;
    }

    private static IEnumerable<IOperation> PositionalPatternArguments(IRecursivePatternOperation pattern, IParameterSymbol parameter) =>
        parameter.Ordinal == 0 && parameter.RefKind == RefKind.None && PatternInput(pattern) is { } input ? [input] : [];
}
