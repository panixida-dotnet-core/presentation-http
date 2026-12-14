using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static bool IsSourceCall(IOperation operation) => !operation.IsImplicit && operation switch
    {
        IInvocationOperation or IObjectCreationOperation { Constructor: not null } => true,
        IPropertyReferenceOperation { Property.GetMethod: not null } property => ReadsProperty(property),
        _ => false
    };

    internal static IMethodSymbol SourceMethod(IOperation call) => call switch
    {
        IInvocationOperation invocation => invocation.TargetMethod,
        IObjectCreationOperation creation => creation.Constructor!,
        _ => ((IPropertyReferenceOperation)call).Property.GetMethod!
    };

    internal static ImmutableArray<IArgumentOperation> CallArguments(IOperation? call) => call switch
    {
        IInvocationOperation invocation => invocation.Arguments,
        IObjectCreationOperation creation => creation.Arguments,
        IPropertyReferenceOperation property => property.Arguments,
        _ => []
    };

    internal static bool MatchesCallParameter(IOperation? call, IArgumentOperation argument, IParameterSymbol parameter) =>
        call is IPropertyReferenceOperation or IInvocationOperation { TargetMethod.MethodKind: MethodKind.DelegateInvoke }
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
