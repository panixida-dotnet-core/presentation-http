using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<IMethodSymbol> DeconstructMethods(DeconstructionInfo info, bool includeConversions = false) =>
        new[] { info.Method, includeConversions ? info.Conversion?.MethodSymbol : null }.OfType<IMethodSymbol>()
            .Concat(info.Nested.IsDefaultOrEmpty ? [] : info.Nested.SelectMany(nested => DeconstructMethods(nested, includeConversions)));

    private static DeconstructionInfo DeconstructInfo(IDeconstructionAssignmentOperation operation) =>
        operation.SemanticModel!.GetDeconstructionInfo((AssignmentExpressionSyntax)operation.Syntax);

    private static IEnumerable<IOperation> DeconstructArguments(IDeconstructionAssignmentOperation operation, IParameterSymbol parameter)
    {
        var receiver = DeconstructInfo(operation).Method?.Parameters.FirstOrDefault(candidate => candidate.RefKind == RefKind.None);
        return HttpSymbols.Same(receiver?.OriginalDefinition, parameter.OriginalDefinition) ? [operation.Value] : [];
    }

    private static IDeconstructionAssignmentOperation? DeconstructionWrite(IOperation operation)
    {
        var target = operation;
        while (target.Parent is ITupleOperation tuple)
        {
            target = tuple;
        }

        return target.Parent is IDeconstructionAssignmentOperation assignment && assignment.Target == target ? assignment : null;
    }

    private static IOperation DeconstructedValue(IPropertyReferenceOperation property)
    {
        var assignment = DeconstructionWrite(property)!;
        return FindDeconstructedValue(property, assignment.Target, assignment.Value) ?? assignment;
    }

    private static IOperation? FindDeconstructedValue(IPropertyReferenceOperation property, IOperation target, IOperation value)
    {
        if (target == property)
        {
            return value;
        }

        return target is ITupleOperation targets && Unwrap(value) is ITupleOperation values
            ? targets.Elements.Zip(values.Elements, (element, elementValue) => FindDeconstructedValue(property, element, elementValue))
                .OfType<IOperation>().FirstOrDefault() : null;
    }
}
