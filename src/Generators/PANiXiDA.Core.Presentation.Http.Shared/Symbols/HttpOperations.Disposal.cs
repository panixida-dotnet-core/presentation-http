using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string DisposeAsyncMethodName = "DisposeAsync";

    internal static bool IsObservedAsyncDisposal(IOperation? operation) =>
        operation is IUsingOperation { IsAsynchronous: true } or IUsingDeclarationOperation { IsAsynchronous: true };

    private static IEnumerable<IMethodSymbol> DisposalMethods(IOperation resources, bool asynchronous, Compilation compilation,
        Func<IOperation, IOperation> resolve) => DisposalTargets(resources, asynchronous, compilation, resolve).Select(target => target.Method);

    internal static IEnumerable<(IOperation Resource, IMethodSymbol Method)> DisposalTargets(IOperation resources, bool asynchronous,
        Compilation compilation, Func<IOperation, IOperation> resolve)
    {
        var values = resources is IVariableDeclarationGroupOperation declarations
            ? declarations.Declarations.SelectMany(declaration => declaration.Declarators)
                .SelectMany(variable => variable.ChildOperations).OfType<IVariableInitializerOperation>()
                .Select(initializer => initializer.Value)
            : [resources];

        return values.Select(value => (Resource: value, Method: asynchronous ? AsyncDisposeMethod(value, resolve(value), compilation)
                : DisposeMethod(resolve(value), compilation)))
            .Where(target => target.Method is not null).Select(target => (target.Resource, target.Method!));
    }

    private static IMethodSymbol? DisposeMethod(IOperation resource, Compilation compilation)
    {
        var value = Unwrap(resource)!;
        if (KnownReceiverType(value) is not { } type)
        {
            return null;
        }

        if (type.IsRefLikeType && DisposePattern(type, value, WellKnownMemberNames.DisposeMethodName) is { ReturnsVoid: true } pattern)
        {
            return pattern;
        }

        return compilation.GetSpecialType(SpecialType.System_IDisposable).GetMembers(WellKnownMemberNames.DisposeMethodName)
            .Select(type.FindImplementationForInterfaceMember).OfType<IMethodSymbol>().FirstOrDefault();
    }

    private static IMethodSymbol? AsyncDisposeMethod(IOperation declaredResource, IOperation resolvedResource, Compilation compilation)
    {
        if (KnownReceiverType(Unwrap(resolvedResource)!) is not { } type)
        {
            return null;
        }

        if (DisposePattern(declaredResource.Type!, declaredResource, DisposeAsyncMethodName) is { ReturnsVoid: false } pattern)
        {
            return pattern.ContainingType.TypeKind == TypeKind.Interface
                ? EnumerationImplementation(pattern, type) : DisposeImplementation(pattern, type);
        }

        return compilation.GetTypesByMetadataName(HttpMetadataNames.AsyncDisposable)
            .SelectMany(contract => contract.GetMembers(DisposeAsyncMethodName)).Select(type.FindImplementationForInterfaceMember)
            .OfType<IMethodSymbol>().FirstOrDefault();
    }

    private static IMethodSymbol DisposeImplementation(IMethodSymbol pattern, INamedTypeSymbol receiver) =>
        receiver.GetMembers(pattern.Name).OfType<IMethodSymbol>().FirstOrDefault(method => UsesDisposeSlot(method, pattern))
        ?? DisposeImplementation(pattern, receiver.BaseType!);

    private static bool UsesDisposeSlot(IMethodSymbol method, IMethodSymbol pattern)
    {
        while (!HttpSymbols.Same(method.OriginalDefinition, pattern.OriginalDefinition) && method.OverriddenMethod is { } overridden)
        {
            method = overridden;
        }

        return HttpSymbols.Same(method.OriginalDefinition, pattern.OriginalDefinition);
    }

    private static IMethodSymbol? DisposePattern(ITypeSymbol type, IOperation resource, string methodName)
    {
        var receiver = SyntaxFactory.DefaultExpression(SyntaxFactory.ParseTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
        var member = SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, receiver,
            SyntaxFactory.IdentifierName(methodName));
        var call = SyntaxFactory.InvocationExpression(member);
        var symbol = resource.SemanticModel!.GetSpeculativeSymbolInfo(resource.Syntax.SpanStart, call, SpeculativeBindingOption.BindAsExpression).Symbol;
        return symbol is IMethodSymbol { IsExtensionMethod: false } method ? method : null;
    }
}
