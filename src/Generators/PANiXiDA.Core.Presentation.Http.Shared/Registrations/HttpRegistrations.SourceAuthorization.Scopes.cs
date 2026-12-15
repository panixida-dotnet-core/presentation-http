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
        foreach (var declaration in SourceCallbackDeclarations(endpoint))
        {
            if (declaration is IAnonymousFunctionOperation lambda)
            {
                IndexSourceCallbackScopes(lambda.Symbol, lambda, scopes, entry);
            }

            if (declaration is ILocalFunctionOperation local)
            {
                IndexSourceCallbackScopes(local.Symbol, null, scopes, entry);
            }
        }

        return scopes;
    }

    private void IndexSourceCallbackScopes(IMethodSymbol callback, IAnonymousFunctionOperation? lambda,
        Dictionary<IMethodSymbol, List<MappingScope>> scopes, MappingScope entry)
    {
        var roots = SourceCallbackRoots(callback, lambda, scopes, entry).ToArray();
        foreach (var root in roots)
        {
            IndexMappingScopes(root, scopes);
        }
    }

    private IEnumerable<MappingScope> SourceCallbackRoots(IMethodSymbol callback, IAnonymousFunctionOperation? lambda,
        Dictionary<IMethodSymbol, List<MappingScope>> scopes, MappingScope entry)
    {
        var method = HttpSymbols.MethodDefinition(callback);
        if (scopes.ContainsKey(method))
        {
            return [];
        }

        return callback.ContainingSymbol is IMethodSymbol owner
            ? SourceScopes(owner, scopes, entry).Where(parent => lambda is not null || LocalFunctionCaptures(parent, method).Any())
                .Select(parent => MappingCalls(callback, lambda: lambda, lexicalParent: parent))
            : [MappingCalls(callback, lambda: lambda)];
    }

    private IEnumerable<IOperation> SourceCallbackDeclarations(INamedTypeSymbol endpoint)
    {
        return endpoint.DeclaringSyntaxReferences.SelectMany(reference =>
        {
            var root = reference.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(root.SyntaxTree);
            return EndpointNodes(root).Where(node => node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
                .Select(node => model.GetOperation(node, cancellationToken)).OfType<IOperation>();
        });
    }

    private void IndexMappingScopes(MappingScope root, Dictionary<IMethodSymbol, List<MappingScope>> scopes)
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
            if (scope.NeverInvoked)
            {
                continue;
            }

            foreach (var callback in ExternalCallbackScopes(scope))
            {
                IndexMappingScopes(callback, scopes);
            }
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
