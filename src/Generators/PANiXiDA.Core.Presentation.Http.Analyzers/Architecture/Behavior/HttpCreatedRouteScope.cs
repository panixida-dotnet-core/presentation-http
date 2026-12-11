using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Behavior;

internal sealed class HttpCreatedRouteScope(Compilation compilation, INamedTypeSymbol? endpointContract, CancellationToken token)
{
    private readonly ConcurrentDictionary<SyntaxTree, bool> endpointFiles = new();
    private readonly Lazy<ILookup<SyntaxTree, SyntaxReference>> handlerDeclarations = new(() => MappedHandlers(compilation, endpointContract, token));

    internal bool Contains(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        var tree = invocation.SyntaxTree;
        return endpointFiles.GetOrAdd(tree, source => source.GetRoot(cancellationToken).DescendantNodes()
                .OfType<TypeDeclarationSyntax>().Select(declaration => model.GetDeclaredSymbol(declaration, cancellationToken))
                .OfType<INamedTypeSymbol>().Any(type => IsEndpoint(type, endpointContract)))
            || handlerDeclarations.Value[tree].Any(handler => handler.Span.Contains(invocation.Span));
    }

    private static ILookup<SyntaxTree, SyntaxReference> MappedHandlers(Compilation compilation, INamedTypeSymbol? endpointContract, CancellationToken token)
    {
        var registrations = new HttpRegistrations(new HttpSymbols(compilation), token);
        return compilation.GetSymbolsWithName(static _ => true, SymbolFilter.Type, token).OfType<INamedTypeSymbol>()
            .Where(type => IsEndpoint(type, endpointContract)).SelectMany(registrations.ForEndpoint)
            .Select(registration => registration.HandlerMethod).OfType<IMethodSymbol>()
            .SelectMany(method => HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences)
            .ToLookup(declaration => declaration.SyntaxTree);
    }

    private static bool IsEndpoint(INamedTypeSymbol type, INamedTypeSymbol? endpointContract) =>
        HttpSymbols.IsConcrete(type) && HttpSymbols.Implements(type, endpointContract);
}
