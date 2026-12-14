using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string ActionTypeName = "global::System.Action";
    private const string InferredTypeName = "var";
    private const string SpreadIterationVariable = "_";

    private static IEnumerable<IMethodSymbol> SpreadMethods(ISpreadOperation spread, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        var collection = Unwrap(resolve(spread.Operand))!;
        var (enumeration, definitelyEmpty) = SpreadEnumerationMethods(spread, collection, compilation);
        return spread.ElementConversion.MethodSymbol is { } conversion && !definitelyEmpty && !IsEmptyEnumeration(collection, resolve)
            && !SpreadOnlyLiftsNullElements(spread, collection, conversion, resolve) ? enumeration.Append(conversion) : enumeration;
    }

    private static bool SpreadOnlyLiftsNullElements(ISpreadOperation spread, IOperation collection, IMethodSymbol conversion,
        Func<IOperation, IOperation> resolve) => collection is IArrayCreationOperation array
        && LiftsType(spread.ElementType, conversion.Parameters[0].Type) && HasOnlyNullArrayElements(array, resolve);

    private static (IEnumerable<IMethodSymbol> Methods, bool DefinitelyEmpty) SpreadEnumerationMethods(ISpreadOperation spread,
        IOperation collection, Compilation compilation)
    {
        if (spread.Operand.Type is IArrayTypeSymbol)
        {
            return ([], false);
        }

        var operand = ((SpreadElementSyntax)spread.Syntax).Expression;
        var loop = SyntaxFactory.ForEachStatement(SyntaxFactory.IdentifierName(InferredTypeName),
            SyntaxFactory.Identifier(SpreadIterationVariable), operand, SyntaxFactory.Block());
        var info = SpreadEnumerationInfo(operand, loop, spread.SemanticModel!);
        var (getEnumerator, moveNext, dispose, enumeratorType) = BoundEnumerationMethods(info, collection);
        if (MayBypassSpreadEnumerator(collection, getEnumerator))
        {
            return ([], false);
        }

        var definitelyEmpty = ReturnsOnlyBoolean(moveNext, compilation, value: false);
        var current = definitelyEmpty ? null : EnumerationImplementation(info.CurrentProperty?.GetMethod, enumeratorType);
        return (new[] { getEnumerator, moveNext, current, dispose }.OfType<IMethodSymbol>(), definitelyEmpty);
    }

    private static ForEachStatementInfo SpreadEnumerationInfo(ExpressionSyntax operand, ForEachStatementSyntax loop, SemanticModel model)
    {
        if (model.TryGetSpeculativeSemanticModel(operand.SpanStart, loop, out var speculative))
        {
            return speculative.GetForEachStatementInfo(loop);
        }

        var lambda = SyntaxFactory.ParenthesizedLambdaExpression(SyntaxFactory.Block(loop));
        var cast = SyntaxFactory.CastExpression(SyntaxFactory.ParseTypeName(ActionTypeName), SyntaxFactory.ParenthesizedExpression(lambda));
        var wrapped = SyntaxFactory.EqualsValueClause(cast);
        return model.TryGetSpeculativeSemanticModel(operand.SpanStart, wrapped, out speculative)
            ? speculative.GetForEachStatementInfo(wrapped.DescendantNodes().OfType<ForEachStatementSyntax>().First()) : default;
    }

    private static bool MayBypassSpreadEnumerator(IOperation collection, IMethodSymbol? getEnumerator)
    {
        if (collection.Type is not INamedTypeSymbol type || getEnumerator is null)
        {
            return false;
        }

        return type.AllInterfaces.Any(contract => contract.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_ICollection_T)
            || !getEnumerator.ReturnType.IsValueType && type.AllInterfaces
                .Where(contract => contract.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                .SelectMany(contract => contract.GetMembers(nameof(System.Collections.IEnumerable.GetEnumerator)))
                .Any(method => !HttpSymbols.Same(type.FindImplementationForInterfaceMember(method) ?? method, getEnumerator));
    }
}
