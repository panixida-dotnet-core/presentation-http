using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<(IOperation Operation, IMethodSymbol Method)> SourceCalls(IOperation operation, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        var (sourceOperator, first, second, lifted) = SourceOperator(operation);
        if (sourceOperator is not null && (!lifted || !HasNullOperand(first!, second, resolve)))
        {
            foreach (var target in ExecutedMethods(sourceOperator, compilation))
            {
                yield return (operation, target);
            }
        }

        if (operation is IFieldReferenceOperation { Field: { IsStatic: true, IsConst: false } field })
        {
            foreach (var initializer in field.ContainingType.StaticConstructors)
            {
                yield return (operation, initializer);
            }
        }

        if (OrdinarySourceMethod(operation) is { } method)
        {
            foreach (var target in ExecutedMethods(method, compilation))
            {
                yield return (operation, target);
            }
        }
    }

    private static IMethodSymbol? OrdinarySourceMethod(IOperation? call) => call switch
    {
        IInvocationOperation invocation => invocation.TargetMethod,
        { IsImplicit: true } => null,
        IObjectCreationOperation creation => creation.Constructor,
        IEventAssignmentOperation { EventReference: IEventReferenceOperation reference } assignment =>
            assignment.Adds ? reference.Event.AddMethod : reference.Event.RemoveMethod,
        IPropertyReferenceOperation property when ReadsProperty(property) => property.Property.GetMethod,
        _ => WrittenProperty(call)?.Property.SetMethod
    };

    internal static SyntaxNode SourceCallSite(IOperation call) => call switch
    {
        IPropertyReferenceOperation property when !ReadsProperty(property) => DeconstructionWrite(property)!.Syntax,
        IFieldReferenceOperation field => FieldAccessSite(field),
        _ => call.Syntax
    };

    private static SyntaxNode FieldAccessSite(IFieldReferenceOperation field) => field.Parent is ISimpleAssignmentOperation assignment && assignment.Target == field
        ? assignment.Syntax : DeconstructionWrite(field)?.Syntax ?? field.Syntax;

    internal static IEnumerable<IOperation> CallParameterValues(IOperation? call, IParameterSymbol parameter, CancellationToken cancellationToken) => call switch
    {
        _ when parameter.ContainingSymbol is IMethodSymbol
        { MethodKind: MethodKind.Conversion or MethodKind.UserDefinedOperator or MethodKind.EventAdd or MethodKind.EventRemove } =>
            SourceOperands(call).Skip(parameter.Ordinal).Take(1),
        _ when IsImplicitDefaultConstructor(OrdinarySourceMethod(call)) => BaseConstructorDefault(call!, parameter, cancellationToken),
        _ when WrittenProperty(call) is { } property && parameter.Ordinal == property.Property.Parameters.Length => [WrittenValue(call!)],
        _ => CallArguments(call).Where(argument => MatchesCallParameter(call, argument, parameter)).Select(argument => argument.Value)
    };

    internal static bool SameCallArgumentOrigins(IOperation? left, IOperation? right, Func<IOperation, IOperation> leftOrigin,
        Func<IOperation, IOperation> rightOrigin) => CallValues(left).Select(value => leftOrigin(value).Syntax.GetLocation())
            .SequenceEqual(CallValues(right).Select(value => rightOrigin(value).Syntax.GetLocation()));

    private static IEnumerable<IOperation> CallValues(IOperation? call)
    {
        var values = SourceOperands(call).Concat(CallArguments(call).Select(argument => argument.Value));
        return WrittenProperty(call) is null ? values : values.Append(WrittenValue(call!));
    }

    private static ImmutableArray<IOperation> SourceOperands(IOperation? operation) => operation is IEventAssignmentOperation assignment
        ? [assignment.HandlerValue] : OperatorOperands(operation);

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
