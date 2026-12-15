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
        var invoked = entry.SelfAndHelpers().ToLookup(scope => HttpSymbols.MethodDefinition(scope.Method), SymbolEqualityComparer.Default);
        foreach (var reference in endpoint.DeclaringSyntaxReferences)
        {
            var root = reference.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(root.SyntaxTree);
            var bodies = root.DescendantNodes(node => node == root || node is not TypeDeclarationSyntax)
                .OfType<InvocationExpressionSyntax>()
                .Select(node => model.GetOperation(node, cancellationToken)).OfType<IInvocationOperation>()
                .Where(call => IsAuthorization(call) || IsSourceRegistration(call, inspected))
                .ToLookup(call => model.GetEnclosingSymbol(call.Syntax.SpanStart, cancellationToken), SymbolEqualityComparer.Default);
            foreach (var body in bodies)
            {
                var declarations = body.Where(IsAuthorization).ToArray();
                var candidates = body.Where(call => IsSourceRegistration(call, inspected)).ToArray();
                if (candidates.Length == 0)
                {
                    continue;
                }

                var scopes = SourceScopes(body.Key, invoked, entry).ToArray();
                foreach (var call in candidates.Where(call => scopes.Any(scope => SourceRegistrationMissingIntent(call, scope, entry, group, declarations))))
                {
                    yield return call.Syntax.GetLocation();
                }
            }
        }
    }

    private bool IsSourceRegistration(IInvocationOperation call, HashSet<Location> inspected) =>
        IsRouteRegistration(call) && HttpSymbols.Same(HttpOperations.Unwrap(HttpOperations.Receiver(call))!.Type, symbols.MapBuilder)
            && !inspected.Contains(call.Syntax.GetLocation());

    private IEnumerable<MappingScope> SourceScopes(ISymbol? owner, ILookup<ISymbol?, MappingScope> invoked, MappingScope entry)
    {
        if (owner is not IMethodSymbol method)
        {
            return [new MappingScope(entry.Method, null, null, null, false, null)];
        }

        var known = invoked[HttpSymbols.MethodDefinition(method)].ToArray();
        return known.Length > 0 ? known : LexicalScopes(method, invoked, entry);
    }

    private IEnumerable<MappingScope> LexicalScopes(IMethodSymbol method, ILookup<ISymbol?, MappingScope> invoked, MappingScope entry)
    {
        if (method.ContainingSymbol is not IMethodSymbol parent)
        {
            return [MappingCalls(method)];
        }

        var lambda = method.MethodKind == MethodKind.AnonymousFunction ? SourceLambda(method) : null;
        return SourceScopes(parent, invoked, entry).Select(scope => MappingCalls(method, lambda: lambda, lexicalParent: scope));
    }

    private IAnonymousFunctionOperation? SourceLambda(IMethodSymbol method)
    {
        var syntax = method.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        return symbols.Compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax, cancellationToken) as IAnonymousFunctionOperation;
    }

    private bool SourceRegistrationMissingIntent(IInvocationOperation call, MappingScope scope, MappingScope entry, INamedTypeSymbol? group,
        IInvocationOperation[] declarations)
    {
        var mapping = new ScopedOperation(scope, call);
        var receiver = mapping.With(HttpOperations.Receiver(call)!);
        var authorization = declarations.Select(mapping.With).Concat(scope.AllCalls().Where(IsScopedAuthorization)).ToArray();
        return AuthorizationPaths(receiver, []).Any(path => MissingIntent(path, mapping, entry, group, authorization)
            && !SourceGroupAuthorized(path.Root, scope));
    }

    private bool SourceGroupAuthorized(ScopedOperation builder, MappingScope scope)
    {
        for (var current = scope; current.Lambda is { } lambda && current.LexicalParent is { } parent; current = parent)
        {
            var capture = lambda.Syntax.Parent!;
            if (parent.AllCalls().Any(declaration => CoversCapturedBuilderGroup(declaration, parent, capture, builder)))
            {
                return true;
            }
        }

        return false;
    }

    private bool CoversCapturedBuilderGroup(ScopedOperation declaration, MappingScope parent, SyntaxNode capture, ScopedOperation builder) =>
        IsScopedAuthorization(declaration) && ProjectSyntax(declaration, parent)!.Span.End < capture.SpanStart
        && TargetsBuilderGroup(ScopedOrigin(declaration.With(HttpOperations.Receiver((IInvocationOperation)declaration.Operation)!)), builder)
        && RunTogether(declaration, scope => scope == parent ? capture : null);

    private bool IsScopedAuthorization(ScopedOperation site) => IsAuthorization((IInvocationOperation)site.Operation);
}
