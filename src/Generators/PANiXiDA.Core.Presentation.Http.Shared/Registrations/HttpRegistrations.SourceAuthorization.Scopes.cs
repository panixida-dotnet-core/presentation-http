using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private Dictionary<IMethodSymbol, List<MappingScope>> SourceInvocationScopes(INamedTypeSymbol endpoint, MappingScope entry)
    {
        var scopes = new Dictionary<IMethodSymbol, List<MappingScope>>(SymbolEqualityComparer.Default);
        IndexMappingScopes(entry, scopes);
        foreach (var callback in SourceCallbacks(endpoint))
        {
            if (scopes.ContainsKey(HttpSymbols.MethodDefinition(callback.Symbol)))
            {
                continue;
            }

            foreach (var root in LexicalScopes(callback.Symbol, scopes, entry, callback).ToArray())
            {
                IndexMappingScopes(root, scopes);
            }
        }

        return scopes;
    }

    private IEnumerable<IAnonymousFunctionOperation> SourceCallbacks(INamedTypeSymbol endpoint)
    {
        return endpoint.DeclaringSyntaxReferences.SelectMany(reference =>
        {
            var root = reference.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(root.SyntaxTree);
            return EndpointNodes(root).OfType<AnonymousFunctionExpressionSyntax>()
                .Select(node => model.GetOperation(node, cancellationToken)).OfType<IAnonymousFunctionOperation>();
        });
    }

    private static void IndexMappingScopes(MappingScope root, Dictionary<IMethodSymbol, List<MappingScope>> scopes)
    {
        foreach (var scope in root.SelfAndHelpers())
        {
            var method = HttpSymbols.MethodDefinition(scope.Method);
            if (!scopes.TryGetValue(method, out var invocations))
            {
                invocations = [];
                scopes.Add(method, invocations);
            }

            invocations.Add(scope);
        }
    }

    private IEnumerable<MappingScope> SourceScopes(ISymbol? owner, Dictionary<IMethodSymbol, List<MappingScope>> invoked, MappingScope entry)
    {
        if (owner is not IMethodSymbol method)
        {
            return [new MappingScope(entry.Method, null, null, null, false, null)];
        }

        return invoked.TryGetValue(HttpSymbols.MethodDefinition(method), out var known)
            ? known : LexicalScopes(method, invoked, entry);
    }

    private IEnumerable<MappingScope> LexicalScopes(IMethodSymbol method, Dictionary<IMethodSymbol, List<MappingScope>> invoked, MappingScope entry,
        IAnonymousFunctionOperation? callback = null)
    {
        if (method.ContainingSymbol is not IMethodSymbol parent)
        {
            return [MappingCalls(method, lambda: callback)];
        }

        return SourceScopes(parent, invoked, entry).Select(scope => MappingCalls(method, lambda: callback, lexicalParent: scope));
    }

    private static MappingScope InvocationRoot(MappingScope scope)
    {
        while (scope.Caller is { } caller)
        {
            scope = caller;
        }

        return scope;
    }
}
