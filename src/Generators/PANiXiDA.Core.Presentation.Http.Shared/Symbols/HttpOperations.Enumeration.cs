using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<(IOperation Operation, IMethodSymbol Method, bool AwaitsResult)> EnumerationCalls(IForEachLoopOperation loop, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        var info = EnumerationInfo(loop);
        var collection = Unwrap(resolve(loop.Collection))!;
        var (getEnumerator, moveNext, dispose, exactEnumeratorType) = BoundEnumerationMethods(info, collection);
        var elementCalls = IsEmptyEnumeration(collection, resolve)
            || ReturnsOnlyBoolean(moveNext, compilation, value: false, awaitsResult: loop.IsAsynchronous)
            ? [] : EnumerationElementCalls(loop, info, exactEnumeratorType, resolve)
                .Select(call => (call.Operation, Method: (IMethodSymbol?)call.Method, AwaitsResult: false));

        IEnumerable<(IOperation Operation, IMethodSymbol? Method, bool AwaitsResult)> calls = elementCalls
            .Prepend((loop.Collection, moveNext, loop.IsAsynchronous)).Prepend((loop.Collection, getEnumerator, false))
            .Append((loop, dispose, loop.IsAsynchronous));
        return calls.Where(call => call.Method is not null).Select(call => (call.Operation, call.Method!, call.AwaitsResult));
    }

    private static ForEachStatementInfo EnumerationInfo(IForEachLoopOperation loop) =>
        loop.SemanticModel!.GetForEachStatementInfo((CommonForEachStatementSyntax)loop.Syntax);

    private static (IMethodSymbol? GetEnumerator, IMethodSymbol? MoveNext, IMethodSymbol? Dispose, INamedTypeSymbol? EnumeratorType)
        BoundEnumerationMethods(ForEachStatementInfo info, IOperation collection)
    {
        var getEnumerator = EnumerationImplementation(info.GetEnumeratorMethod, KnownReceiverType(collection));
        var enumeratorType = getEnumerator?.ReturnType is INamedTypeSymbol { IsSealed: true } exactType ? exactType : null;
        return (getEnumerator, EnumerationImplementation(info.MoveNextMethod, enumeratorType),
            EnumerationImplementation(info.DisposeMethod, enumeratorType), enumeratorType);
    }

    private static IMethodSymbol? EnumerationImplementation(IMethodSymbol? method, INamedTypeSymbol? receiverType) =>
        method?.ContainingType.TypeKind == TypeKind.Interface && receiverType is not null
            ? receiverType.FindImplementationForInterfaceMember(method) as IMethodSymbol
            : method;

    internal static bool IsNonEmptyArray(IOperation? operation, Func<IOperation, IOperation> resolve)
    {
        var collection = operation is null ? null : Unwrap(resolve(operation));
        return collection switch
        {
            IArrayCreationOperation array => array.DimensionSizes.All(size => BoundConstant(size, resolve).Value is int length && length > 0),
            ICollectionExpressionOperation { Type: IArrayTypeSymbol } expression =>
                !expression.Elements.IsEmpty && expression.Elements.All(element => element is not ISpreadOperation),
            _ => false
        };
    }

    internal static bool IsEmptyEnumeration(IOperation collection, Func<IOperation, IOperation> resolve) => collection switch
    {
        IArrayCreationOperation array => array.DimensionSizes.Any(size => BoundConstant(size, resolve).Value is 0),
        IInvocationOperation { TargetMethod: { Name: nameof(Array.Empty), ContainingType.SpecialType: SpecialType.System_Array } } => true,
        _ => false
    };
}
