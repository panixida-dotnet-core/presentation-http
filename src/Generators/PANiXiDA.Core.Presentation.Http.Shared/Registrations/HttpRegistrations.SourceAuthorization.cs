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

        invoked ??= SourceInvocationScopes(endpoint, entry);
        foreach (var location in MissingCallbackAuthorization(invoked.Values.SelectMany(scopes => scopes), entry, group))
        {
            yield return location;
        }
    }

    private IEnumerable<Location> MissingCallbackAuthorization(IEnumerable<MappingScope> scopes, MappingScope entry, INamedTypeSymbol? group)
    {
        return scopes.GroupBy(InvocationRoot).Where(context => context.Key.ExternalCallback is not null)
            .SelectMany(context =>
            {
                var authorization = context.Key.AllCalls().Where(IsScopedAuthorization).ToArray();
                return context.SelectMany(scope => scope.Calls)
                    .Where(site => IsRouteRegistration((IInvocationOperation)site.Operation))
                    .Where(mapping => SourceRegistrationMissingIntent(mapping, entry, group, authorization))
                    .Select(mapping => mapping.Syntax.GetLocation());
            });
    }

    private bool IsSourceRegistration(IInvocationOperation call) =>
        IsRouteRegistration(call) && HttpSymbols.Same(HttpOperations.Unwrap(HttpOperations.Receiver(call))!.Type, symbols.MapBuilder);

    private static IEnumerable<MappingScope> SourceRegistrationContexts(IInvocationOperation call, MappingScope[] scopes, MappingScope entry, bool inspected) =>
        inspected ? scopes.Where(scope => InvocationRoot(scope) != entry
            && scope.Calls.Any(site => HttpOperations.SameSyntax(site.Operation, call))) : scopes.Where(scope => !scope.NeverInvoked);

    private static IEnumerable<SyntaxNode> EndpointNodes(SyntaxNode root) => root.DescendantNodes(node => node == root || node is not TypeDeclarationSyntax);

    private bool SourceRegistrationMissingIntent(IInvocationOperation call, MappingScope scope, MappingScope entry, INamedTypeSymbol? group,
        IInvocationOperation[] declarations)
    {
        var mapping = new ScopedOperation(scope, call);
        var authorization = declarations.Select(mapping.With).Concat(InvocationRoot(scope).AllCalls().Where(IsScopedAuthorization)).ToArray();
        return SourceRegistrationMissingIntent(mapping, entry, group, authorization);
    }

    private bool SourceRegistrationMissingIntent(ScopedOperation mapping, MappingScope entry, INamedTypeSymbol? group, ScopedOperation[] authorization)
    {
        var receiver = mapping.With(HttpOperations.Receiver((IInvocationOperation)mapping.Operation)!);
        return AuthorizationPaths(receiver, []).Any(path => MissingIntent(path, mapping, entry, group, authorization)
            && !SourceGroupAuthorized(path, mapping.Scope));
    }

    private bool IsScopedAuthorization(ScopedOperation site) => IsAuthorization((IInvocationOperation)site.Operation);
}
