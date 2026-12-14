using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<IMethodSymbol> DisposalMethods(IOperation resources, Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        var values = resources is IVariableDeclarationGroupOperation declarations
            ? declarations.Declarations.SelectMany(declaration => declaration.Declarators)
                .SelectMany(variable => variable.ChildOperations).OfType<IVariableInitializerOperation>()
                .Select(initializer => initializer.Value)
            : [resources];

        return values.Select(value => DisposeMethod(resolve(value), compilation)).OfType<IMethodSymbol>();
    }

    private static IMethodSymbol? DisposeMethod(IOperation resource, Compilation compilation)
    {
        var value = Unwrap(resource)!;
        if (value.ConstantValue is { HasValue: true, Value: null } || value.Type is not INamedTypeSymbol type
            || !(type.IsSealed || value is IObjectCreationOperation))
        {
            return null;
        }

        if (type.IsRefLikeType && DisposePattern(type, value) is { } pattern)
        {
            return pattern;
        }

        return compilation.GetSpecialType(SpecialType.System_IDisposable).GetMembers(WellKnownMemberNames.DisposeMethodName)
            .Select(type.FindImplementationForInterfaceMember).OfType<IMethodSymbol>().FirstOrDefault();
    }

    private static IMethodSymbol? DisposePattern(INamedTypeSymbol type, IOperation resource)
    {
        var receiver = SyntaxFactory.DefaultExpression(SyntaxFactory.ParseTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        var member = SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, receiver,
            SyntaxFactory.IdentifierName(WellKnownMemberNames.DisposeMethodName));
        var call = SyntaxFactory.InvocationExpression(member);
        var symbol = resource.SemanticModel!.GetSpeculativeSymbolInfo(resource.Syntax.SpanStart, call, SpeculativeBindingOption.BindAsExpression).Symbol;
        return symbol is IMethodSymbol { ReturnsVoid: true, IsExtensionMethod: false } method ? method : null;
    }
}
