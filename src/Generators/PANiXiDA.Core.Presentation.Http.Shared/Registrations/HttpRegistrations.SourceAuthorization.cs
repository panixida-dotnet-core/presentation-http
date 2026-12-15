using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<Location> MissingSourceAuthorization(INamedTypeSymbol endpoint, MappingScope entry, INamedTypeSymbol? group,
        HashSet<Location> inspected)
    {
        Dictionary<IMethodSymbol, List<MappingScope>>? invoked = null;
        foreach (var reference in endpoint.DeclaringSyntaxReferences)
        {
            var root = reference.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(root.SyntaxTree);
            var bodies = EndpointNodes(root)
                .OfType<InvocationExpressionSyntax>()
                .Select(node => model.GetOperation(node, cancellationToken)).OfType<IInvocationOperation>()
                .Where(call => IsAuthorization(call) || IsSourceRegistration(call))
                .ToLookup(call => model.GetEnclosingSymbol(call.Syntax.SpanStart, cancellationToken), SymbolEqualityComparer.Default);
            foreach (var body in bodies)
            {
                var declarations = body.Where(IsAuthorization).ToArray();
                var candidates = body.Where(IsSourceRegistration).ToArray();
                if (candidates.Length == 0)
                {
                    continue;
                }

                invoked ??= SourceInvocationScopes(endpoint, entry);
                var scopes = SourceScopes(body.Key, invoked, entry).ToArray();
                foreach (var call in candidates)
                {
                    var location = call.Syntax.GetLocation();
                    var contexts = SourceRegistrationContexts(call, scopes, entry, inspected.Contains(location));
                    if (contexts.Any(scope => SourceRegistrationMissingIntent(call, scope, entry, group, declarations)))
                    {
                        yield return location;
                    }
                }
            }
        }
    }

    private bool IsSourceRegistration(IInvocationOperation call) =>
        IsRouteRegistration(call) && HttpSymbols.Same(HttpOperations.Unwrap(HttpOperations.Receiver(call))!.Type, symbols.MapBuilder);

    private static IEnumerable<MappingScope> SourceRegistrationContexts(IInvocationOperation call, MappingScope[] scopes, MappingScope entry, bool inspected) =>
        inspected ? scopes.Where(scope => InvocationRoot(scope) != entry
            && scope.Calls.Any(site => HttpOperations.SameSyntax(site.Operation, call))) : scopes;

    private static IEnumerable<SyntaxNode> EndpointNodes(SyntaxNode root) => root.DescendantNodes(node => node == root || node is not TypeDeclarationSyntax);

    private bool SourceRegistrationMissingIntent(IInvocationOperation call, MappingScope scope, MappingScope entry, INamedTypeSymbol? group,
        IInvocationOperation[] declarations)
    {
        var mapping = new ScopedOperation(scope, call);
        var receiver = mapping.With(HttpOperations.Receiver(call)!);
        var authorization = declarations.Select(mapping.With).Concat(InvocationRoot(scope).AllCalls().Where(IsScopedAuthorization)).ToArray();
        return AuthorizationPaths(receiver, []).Any(path => MissingIntent(path, mapping, entry, group, authorization)
            && !SourceGroupAuthorized(path.Root, scope));
    }

    private bool IsScopedAuthorization(ScopedOperation site) => IsAuthorization((IInvocationOperation)site.Operation);
}
