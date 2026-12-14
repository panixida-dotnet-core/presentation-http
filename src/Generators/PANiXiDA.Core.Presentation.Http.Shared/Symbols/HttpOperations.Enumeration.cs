using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<(IOperation Operation, IMethodSymbol Method)> EnumerationCalls(IForEachLoopOperation loop, Compilation compilation,
        Func<IOperation, IOperation> resolve)
    {
        var info = EnumerationInfo(loop);
        var collection = Unwrap(resolve(loop.Collection))!;
        var collectionType = KnownReceiverType(collection);
        var getEnumerator = EnumerationImplementation(info.GetEnumeratorMethod, collectionType);
        var exactEnumeratorType = getEnumerator?.ReturnType is INamedTypeSymbol { IsSealed: true } enumeratorType ? enumeratorType : null;
        var moveNext = EnumerationImplementation(info.MoveNextMethod, exactEnumeratorType);
        var dispose = EnumerationImplementation(info.DisposeMethod, exactEnumeratorType);
        var elementCalls = IsEmptyEnumeration(collection, resolve) || ReturnsOnlyBoolean(moveNext, compilation, value: false)
            ? [] : EnumerationElementCalls(loop, info, exactEnumeratorType, resolve);

        return new[] { getEnumerator, moveNext }.OfType<IMethodSymbol>().Select(method => (loop.Collection, method)).Concat(elementCalls)
            .Concat(new[] { dispose }.OfType<IMethodSymbol>().Select(method => ((IOperation)loop, method)));
    }

    private static ForEachStatementInfo EnumerationInfo(IForEachLoopOperation loop) =>
        loop.SemanticModel!.GetForEachStatementInfo((CommonForEachStatementSyntax)loop.Syntax);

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

    private static bool IsEmptyEnumeration(IOperation collection, Func<IOperation, IOperation> resolve) => collection switch
    {
        IArrayCreationOperation array => array.DimensionSizes.Any(size => BoundConstant(size, resolve).Value is 0),
        IInvocationOperation { TargetMethod: { Name: nameof(Array.Empty), ContainingType.SpecialType: SpecialType.System_Array } } => true,
        _ => false
    };
}
