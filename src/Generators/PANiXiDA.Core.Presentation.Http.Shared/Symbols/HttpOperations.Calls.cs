using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static bool IsSourceCall(IOperation operation) => !operation.IsImplicit && operation switch
    {
        IInvocationOperation or IObjectCreationOperation { Constructor: not null } => true,
        ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Property.SetMethod: not null } } => true,
        IPropertyReferenceOperation { Property.GetMethod: not null } property => ReadsProperty(property),
        _ => false
    };

    internal static IMethodSymbol SourceMethod(IOperation call) => call switch
    {
        IInvocationOperation invocation => invocation.TargetMethod,
        IObjectCreationOperation creation => creation.Constructor!,
        ISimpleAssignmentOperation assignment => ((IPropertyReferenceOperation)assignment.Target).Property.SetMethod!,
        _ => ((IPropertyReferenceOperation)call).Property.GetMethod!
    };

    internal static IEnumerable<IOperation> CallParameterValues(IOperation? call, IParameterSymbol parameter) =>
        call is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation property } assignment
        && parameter.Ordinal == property.Property.Parameters.Length
            ? [assignment.Value]
            : CallArguments(call).Where(argument => MatchesCallParameter(call, argument, parameter)).Select(argument => argument.Value);

    internal static bool SameCallArgumentOrigins(IOperation? left, IOperation? right, Func<IOperation, IOperation> leftOrigin,
        Func<IOperation, IOperation> rightOrigin) => CallValues(left).Select(value => leftOrigin(value).Syntax.GetLocation())
            .SequenceEqual(CallValues(right).Select(value => rightOrigin(value).Syntax.GetLocation()));

    private static IEnumerable<IOperation> CallValues(IOperation? call)
    {
        var values = CallArguments(call).Select(argument => argument.Value);
        return call is ISimpleAssignmentOperation assignment ? values.Append(assignment.Value) : values;
    }

    private static ImmutableArray<IArgumentOperation> CallArguments(IOperation? call) => call switch
    {
        IInvocationOperation invocation => invocation.Arguments,
        IObjectCreationOperation creation => creation.Arguments,
        IPropertyReferenceOperation property => property.Arguments,
        ISimpleAssignmentOperation assignment => ((IPropertyReferenceOperation)assignment.Target).Arguments,
        _ => []
    };

    private static bool MatchesCallParameter(IOperation? call, IArgumentOperation argument, IParameterSymbol parameter) =>
        call is IPropertyReferenceOperation or ISimpleAssignmentOperation or IInvocationOperation { TargetMethod.MethodKind: MethodKind.DelegateInvoke }
            ? argument.Parameter!.Ordinal == parameter.Ordinal
            : HttpSymbols.Same(argument.Parameter!.OriginalDefinition, parameter.OriginalDefinition);

    private static bool ReadsProperty(IPropertyReferenceOperation property)
    {
        if (property.Property.ReturnsByRef)
        {
            return true;
        }

        IOperation target = property;
        while (target.Parent is ITupleOperation tuple)
        {
            target = tuple;
        }

        return target.Parent switch
        {
            ISimpleAssignmentOperation assignment => assignment.Target != target,
            IDeconstructionAssignmentOperation assignment => assignment.Target != target,
            _ => true
        };
    }
}
