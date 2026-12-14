using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string GetPinnableReferenceMethod = "GetPinnableReference";

    private static IEnumerable<IMethodSymbol> PinnableMethods(IVariableDeclaratorOperation variable, Func<IOperation, IOperation> resolve)
    {
        var value = PinnedValue(variable);
        if (value is null || value.Type is IArrayTypeSymbol or { SpecialType: SpecialType.System_String } or { TypeKind: TypeKind.Pointer }
            || BoundConstant(value, resolve) is { HasValue: true, Value: null })
        {
            return [];
        }

        var receiver = (ExpressionSyntax)value.Syntax;
        var member = SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression,
            SyntaxFactory.ParenthesizedExpression(receiver), SyntaxFactory.IdentifierName(GetPinnableReferenceMethod));
        var invocation = SyntaxFactory.InvocationExpression(member);
        var method = variable.SemanticModel!.GetSpeculativeSymbolInfo(receiver.SpanStart, invocation, SpeculativeBindingOption.BindAsExpression).Symbol;
        return new[] { method }.OfType<IMethodSymbol>().Select(pinnable => pinnable.ReducedFrom ?? pinnable);
    }

    private static IOperation? PinnedValue(IVariableDeclaratorOperation variable) => variable.Initializer?.Value is { Kind: OperationKind.None } initializer
        ? initializer.ChildOperations.FirstOrDefault() : null;
}
