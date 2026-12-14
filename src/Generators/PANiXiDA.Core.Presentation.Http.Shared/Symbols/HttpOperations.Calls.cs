using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<(IOperation Operation, IMethodSymbol Method, bool AwaitsResult)> SourceCalls(IOperation operation, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        var calls = operation is IForEachLoopOperation loop
            ? EnumerationCalls(loop, compilation, resolve)
            : InvokedMethods(operation, compilation, resolve).Select(method => (Operation: operation, Method: method,
                AwaitsResult: IsObservedAsyncDisposal(operation)));
        return calls.SelectMany(call => ExecutedMethods(call.Method, compilation).Select(method =>
            (call.Operation, method, call.AwaitsResult && HttpSymbols.Same(method, call.Method))));
    }

    private static IEnumerable<IMethodSymbol> InvokedMethods(IOperation operation, Compilation compilation, Func<IOperation, IOperation> resolve) => operation switch
    {
        IAwaitOperation awaited => AwaitPatternMethods(awaited),
        IWithOperation { CloneMethod.ContainingType: { } recordType } copy => RecordCopyMethods(copy, recordType, resolve),
        IFieldReferenceOperation { Field: { IsStatic: true, IsConst: false } field } => field.ContainingType.StaticConstructors,
        IDeconstructionAssignmentOperation deconstruction => DeconstructMethods(DeconstructInfo(deconstruction)),
        ICollectionExpressionOperation { ConstructMethod: { } constructor } => [constructor],
        ISpreadOperation spread => SpreadMethods(spread, compilation, resolve),
        IUsingOperation statement => DisposalMethods(statement.Resources, statement.IsAsynchronous, compilation, resolve),
        IUsingDeclarationOperation declaration => DisposalMethods(declaration.DeclarationGroup, declaration.IsAsynchronous, compilation, resolve),
        IVariableDeclaratorOperation { Syntax.Parent.Parent: FixedStatementSyntax } variable => PinnableMethods(variable, resolve),
        IListPatternOperation pattern => ListPatternMethods(pattern, compilation, resolve),
        IRecursivePatternOperation pattern => PositionalPatternMethods(pattern, compilation, resolve),
        _ => OperatorAndOrdinaryCalls(operation, compilation, resolve)
    };

    private static IEnumerable<IMethodSymbol> AwaitPatternMethods(IAwaitOperation operation)
    {
        var info = operation.SemanticModel!.GetAwaitExpressionInfo((AwaitExpressionSyntax)operation.Syntax);
        var getAwaiter = info.GetAwaiterMethod;
        return new[] { getAwaiter?.ReducedFrom ?? getAwaiter, info.IsCompletedProperty?.GetMethod, info.GetResultMethod }.OfType<IMethodSymbol>();
    }

    private static IEnumerable<IMethodSymbol> OperatorAndOrdinaryCalls(IOperation operation, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        if (operation is ICompoundAssignmentOperation { InConversion.MethodSymbol: { } inputConversion })
        {
            yield return inputConversion;
        }

        var truthOperator = ShortCircuitTruthOperator(operation, compilation);
        if (truthOperator is not null)
        {
            yield return truthOperator;
        }

        var (sourceOperator, first, second, lifted) = SourceOperator(operation);
        var runsOperator = !lifted || !HasNullOperand(first!, second, resolve);
        if (sourceOperator is not null && runsOperator && !ReturnsOnlyBoolean(truthOperator, compilation, value: true))
        {
            yield return sourceOperator;
        }

        if (runsOperator && operation is ICompoundAssignmentOperation { OutConversion.MethodSymbol: { } outputConversion })
        {
            yield return outputConversion;
        }

        if (OrdinarySourceMethod(operation) is { } method)
        {
            yield return method;
        }
    }

    private static IMethodSymbol? OrdinarySourceMethod(IOperation? call) => call switch
    {
        IInvocationOperation invocation => invocation.TargetMethod,
        IObjectCreationOperation { Parent: IInterpolatedStringHandlerCreationOperation } handler => handler.Constructor,
        { IsImplicit: true } => null,
        IObjectCreationOperation creation => creation.Constructor,
        IEventAssignmentOperation { EventReference: IEventReferenceOperation reference } assignment =>
            assignment.Adds ? reference.Event.AddMethod : reference.Event.RemoveMethod,
        IPropertyReferenceOperation property when ReadsProperty(property) => property.Property.GetMethod,
        _ => WrittenProperty(call)?.Property.SetMethod
    };

    internal static IEnumerable<IMethodSymbol> PropertyGetters(IPropertyReferenceOperation property) =>
        new[] { property.Property.GetMethod }.OfType<IMethodSymbol>();

    internal static SyntaxNode SourceCallSite(IOperation call) => call switch
    {
        IPropertyReferenceOperation property when !ReadsProperty(property) => DeconstructionWrite(property)!.Syntax,
        IFieldReferenceOperation field => FieldAccessSite(field),
        IWithOperation copy => copy.Operand.Syntax,
        IUsingDeclarationOperation declaration => declaration.Syntax.Parent!,
        _ => call.Syntax
    };

    private static SyntaxNode FieldAccessSite(IFieldReferenceOperation field) => field.Parent is ISimpleAssignmentOperation assignment && assignment.Target == field
        ? assignment.Syntax : DeconstructionWrite(field)?.Syntax ?? field.Syntax;

    internal static IEnumerable<IOperation> CallParameterValues(IOperation? call, IParameterSymbol parameter, CancellationToken cancellationToken) => call switch
    {
        IAwaitOperation awaited => [awaited.Operation],
        IWithOperation copy => [copy.Operand],
        ICompoundAssignmentOperation assignment when parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Conversion } conversion =>
            HttpSymbols.Same(assignment.InConversion.MethodSymbol?.OriginalDefinition, conversion.OriginalDefinition)
                ? [CompoundInputValue(assignment, cancellationToken)] : [],
        _ when parameter.ContainingSymbol is IMethodSymbol
        { MethodKind: MethodKind.Conversion or MethodKind.UserDefinedOperator or MethodKind.EventAdd or MethodKind.EventRemove } =>
            SourceOperands(call).Skip(parameter.Ordinal).Take(1),
        IDeconstructionAssignmentOperation deconstruction => DeconstructArguments(deconstruction, parameter),
        IRecursivePatternOperation pattern => PositionalPatternArguments(pattern, parameter),
        IInvocationOperation factory when TaskFactoryCallbackState(factory) is { } state => [state],
        IUsingOperation or IUsingDeclarationOperation => OmittedParameterValue(call, parameter, cancellationToken),
        IVariableDeclaratorOperation variable => [PinnedValue(variable)!],
        _ when IsImplicitDefaultConstructor(OrdinarySourceMethod(call)) => OmittedParameterValue(call!, parameter, cancellationToken),
        _ when WrittenProperty(call) is { } property && parameter.Ordinal == property.Property.Parameters.Length => [WrittenValue(call!)],
        _ => CallArguments(call).Where(argument => MatchesCallParameter(call, argument, parameter)).Select(CallArgumentValue)
    };

    private static IOperation CompoundInputValue(ICompoundAssignmentOperation assignment, CancellationToken cancellationToken) =>
        assignment.Target is ILocalReferenceOperation local
            ? LocalValue(local, cancellationToken, assignment.Syntax.Parent as ExpressionStatementSyntax) ?? local
            : assignment.Target;

    internal static bool SameCallArgumentOrigins(IOperation? left, IOperation? right, Func<IOperation, IOperation> leftOrigin,
        Func<IOperation, IOperation> rightOrigin) => CallValues(left).Select(value => leftOrigin(value).Syntax.GetLocation())
            .SequenceEqual(CallValues(right).Select(value => rightOrigin(value).Syntax.GetLocation()));

    private static IEnumerable<IOperation> CallValues(IOperation? call)
    {
        var values = SourceOperands(call).Concat(CallArguments(call).Select(static argument => CallArgumentValue(argument)));
        return WrittenProperty(call) is null ? values : values.Append(WrittenValue(call!));
    }

    private static ImmutableArray<IOperation> SourceOperands(IOperation? operation) => operation switch
    {
        IEventAssignmentOperation assignment => [assignment.HandlerValue],
        IDeconstructionAssignmentOperation deconstruction => [deconstruction.Value],
        IVariableDeclaratorOperation variable => [.. new[] { variable.Parent }.OfType<IForEachLoopOperation>()
            .SelectMany(loop => EnumerationElementValues(Unwrap(loop.Collection)))],
        ISpreadOperation spread => [.. EnumerationElementValues(Unwrap(spread.Operand))],
        _ => OperatorOperands(operation)
    };

    private static ImmutableArray<IArgumentOperation> CallArguments(IOperation? call) => call switch
    {
        IInvocationOperation invocation => invocation.Arguments,
        IObjectCreationOperation creation => creation.Arguments,
        IPropertyReferenceOperation property => property.Arguments,
        _ => WrittenProperty(call)?.Arguments ?? []
    };

    private static IOperation CallArgumentValue(IArgumentOperation argument)
    {
        if (argument.Value is not IInterpolatedStringHandlerArgumentPlaceholderOperation
            { PlaceholderKind: InterpolatedStringArgumentPlaceholderKind.CallsiteArgument } placeholder)
        {
            return argument.Value;
        }

        var conversion = (IInterpolatedStringHandlerCreationOperation)argument.Parent!.Parent!;
        return CallArguments(conversion.Parent!.Parent)[placeholder.ArgumentIndex].Value;
    }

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

    private static INamedTypeSymbol? KnownReceiverType(IOperation value) =>
        value.ConstantValue is not { HasValue: true, Value: null } && value.Type is INamedTypeSymbol type
            && (type.IsSealed || value is IObjectCreationOperation) ? type : null;
}
