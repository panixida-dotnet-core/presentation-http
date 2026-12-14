using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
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
