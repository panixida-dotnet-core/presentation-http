using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static bool IsSourceCall(IOperation operation) => operation switch
    {
        IConversionOperation conversion => conversion.OperatorMethod is not null,
        { IsImplicit: true } => false,
        IInvocationOperation or IObjectCreationOperation { Constructor: not null } => true,
        IPropertyReferenceOperation property when ReadsProperty(property) => property.Property.GetMethod is not null,
        _ => WrittenProperty(operation)?.Property.SetMethod is not null
    };

    internal static IMethodSymbol SourceMethod(IOperation call) => call switch
    {
        IInvocationOperation invocation => invocation.TargetMethod,
        IObjectCreationOperation creation => creation.Constructor!,
        IConversionOperation conversion => conversion.OperatorMethod!,
        IPropertyReferenceOperation property when ReadsProperty(property) => property.Property.GetMethod!,
        _ => WrittenProperty(call)!.Property.SetMethod!
    };

    internal static SyntaxNode SourceCallSite(IOperation call) =>
        call is IPropertyReferenceOperation property && !ReadsProperty(property) ? DeconstructionWrite(property)!.Syntax : call.Syntax;

    internal static IEnumerable<IOperation> CallParameterValues(IOperation? call, IParameterSymbol parameter) => call switch
    {
        IConversionOperation conversion => [conversion.Operand],
        _ when WrittenProperty(call) is { } property && parameter.Ordinal == property.Property.Parameters.Length => [WrittenValue(call!)],
        _ => CallArguments(call).Where(argument => MatchesCallParameter(call, argument, parameter)).Select(argument => argument.Value)
    };

    internal static bool SameCallArgumentOrigins(IOperation? left, IOperation? right, Func<IOperation, IOperation> leftOrigin,
        Func<IOperation, IOperation> rightOrigin) => CallValues(left).Select(value => leftOrigin(value).Syntax.GetLocation())
            .SequenceEqual(CallValues(right).Select(value => rightOrigin(value).Syntax.GetLocation()));

    private static IEnumerable<IOperation> CallValues(IOperation? call)
    {
        if (call is IConversionOperation conversion)
        {
            return [conversion.Operand];
        }

        var values = CallArguments(call).Select(argument => argument.Value);
        return WrittenProperty(call) is null ? values : values.Append(WrittenValue(call!));
    }

    private static ImmutableArray<IArgumentOperation> CallArguments(IOperation? call) => call switch
    {
        IInvocationOperation invocation => invocation.Arguments,
        IObjectCreationOperation creation => creation.Arguments,
        IPropertyReferenceOperation property => property.Arguments,
        _ => WrittenProperty(call)?.Arguments ?? []
    };

    private static bool MatchesCallParameter(IOperation? call, IArgumentOperation argument, IParameterSymbol parameter) =>
        call is IPropertyReferenceOperation or IAssignmentOperation or IIncrementOrDecrementOperation
            or IInvocationOperation { TargetMethod.MethodKind: MethodKind.DelegateInvoke }
            ? argument.Parameter!.Ordinal == parameter.Ordinal
            : HttpSymbols.Same(argument.Parameter!.OriginalDefinition, parameter.OriginalDefinition);

    private static IPropertyReferenceOperation? WrittenProperty(IOperation? operation) => operation switch
    {
        IAssignmentOperation { Target: IPropertyReferenceOperation property } => property,
        IIncrementOrDecrementOperation { Target: IPropertyReferenceOperation property } => property,
        IPropertyReferenceOperation property when !ReadsProperty(property) && DeconstructionWrite(property) is not null => property,
        _ => null
    };

    private static IOperation WrittenValue(IOperation operation) => operation switch
    {
        ISimpleAssignmentOperation assignment => assignment.Value,
        ICoalesceAssignmentOperation assignment => assignment.Value,
        IPropertyReferenceOperation property => DeconstructedValue(property),
        _ => operation
    };

    private static bool ReadsProperty(IPropertyReferenceOperation property) => property.Property.ReturnsByRef
        || (property.Parent is not ISimpleAssignmentOperation assignment || assignment.Target != property) && DeconstructionWrite(property) is null;
}
