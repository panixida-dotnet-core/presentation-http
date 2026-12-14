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
        var elementCalls = IsEmptyEnumeration(collection, compilation, resolve) || NeverMovesNext(moveNext, compilation)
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

    private static bool IsEmptyEnumeration(IOperation collection, Compilation compilation, Func<IOperation, IOperation> resolve) => collection switch
    {
        IArrayCreationOperation array => array.DimensionSizes.Any(size => resolve(size).ConstantValue.Value is 0),
        IInvocationOperation { TargetMethod: { Name: nameof(Array.Empty) } method } =>
            HttpSymbols.Same(method.ContainingType, compilation.GetSpecialType(SpecialType.System_Array)),
        _ => false
    };

    private static bool NeverMovesNext(IMethodSymbol? method, Compilation compilation)
    {
        if (method is null || !CanInspectImplementation(method, compilation))
        {
            return false;
        }

        var returns = MethodBodies(method, compilation, CancellationToken.None).SelectMany(body => ReturnValues(body, compilation))
            .OfType<IOperation>().ToArray();
        return returns.Length > 0 && returns.All(value => value.ConstantValue.Value is false);
    }
}
