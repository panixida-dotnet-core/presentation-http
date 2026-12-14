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
        var info = loop.SemanticModel!.GetForEachStatementInfo((CommonForEachStatementSyntax)loop.Syntax);
        var collectionType = KnownReceiverType(Unwrap(resolve(loop.Collection))!);
        var getEnumerator = EnumerationImplementation(info.GetEnumeratorMethod, collectionType);
        var exactEnumeratorType = getEnumerator?.ReturnType is INamedTypeSymbol { IsSealed: true } enumeratorType ? enumeratorType : null;
        var moveNext = EnumerationImplementation(info.MoveNextMethod, exactEnumeratorType);
        var current = NeverMovesNext(moveNext, compilation) ? null : EnumerationImplementation(info.CurrentProperty?.GetMethod, exactEnumeratorType);
        var dispose = EnumerationImplementation(info.DisposeMethod, exactEnumeratorType);

        return new[] { getEnumerator, moveNext, current }.OfType<IMethodSymbol>().Select(method => (loop.Collection, method))
            .Concat(new[] { dispose }.OfType<IMethodSymbol>().Select(method => ((IOperation)loop, method)));
    }

    private static IMethodSymbol? EnumerationImplementation(IMethodSymbol? method, INamedTypeSymbol? receiverType) =>
        method?.ContainingType.TypeKind == TypeKind.Interface && receiverType is not null
            ? receiverType.FindImplementationForInterfaceMember(method) as IMethodSymbol
            : method;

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
