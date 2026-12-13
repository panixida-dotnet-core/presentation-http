using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private readonly ConcurrentDictionary<INamedTypeSymbol, bool> groupIntents = new(SymbolEqualityComparer.Default);

    internal IEnumerable<Location> MissingAuthorization(INamedTypeSymbol endpoint, INamedTypeSymbol? group)
    {
        var map = HttpSymbols.ContractMap(endpoint, symbols.Endpoint);
        if (map is null)
        {
            yield break;
        }

        var entry = MappingCalls(map);
        var calls = entry.AllCalls().ToArray();
        var declarations = calls.Where(site => IsAuthorization((IInvocationOperation)site.Operation)).ToArray();
        var reported = new HashSet<Location>();
        foreach (var mapping in calls.Where(site => IsRouteRegistration((IInvocationOperation)site.Operation)))
        {
            var receiver = mapping.With(HttpOperations.Receiver((IInvocationOperation)mapping.Operation)!);
            var location = mapping.Syntax.GetLocation();
            if (AuthorizationPaths(receiver, []).Any(path => MissingIntent(path, mapping, entry, group, declarations))
                && reported.Add(location))
            {
                yield return location;
            }
        }
    }

    private bool MissingIntent(AuthorizationPath path, ScopedOperation mapping, MappingScope entry, INamedTypeSymbol? group,
        ScopedOperation[] declarations)
    {
        var builder = path.Root.Operation is IPropertyReferenceOperation property && IsBuilderGroup(property)
            ? ScopedOrigin(path.Root.With(property.Instance!)) : path.Root;
        if (!HttpSymbols.Same(builder.Operation.Type, symbols.MapBuilder))
        {
            return false;
        }

        var inherits = group is not null && builder.Scope == entry && builder.Operation is IParameterReferenceOperation parameter
            && HttpOperations.IsUnmodified(parameter, cancellationToken) && groupIntents.GetOrAdd(group, GroupDeclaresIntent);
        return !inherits && !declarations.Any(declaration => CoversEndpoint(declaration, mapping, path, builder));
    }

    private bool CoversEndpoint(ScopedOperation declaration, ScopedOperation mapping, AuthorizationPath path, ScopedOperation builder)
    {
        var receiver = ScopedOrigin(declaration.With(HttpOperations.Receiver((IInvocationOperation)declaration.Operation)!));
        return SelectsRegistration(receiver, mapping) && RunTogether(declaration, mapping)
            || receiver.Operation is IPropertyReferenceOperation property && IsBuilderGroup(property)
                && TargetsBuilder(ScopedOrigin(receiver.With(property.Instance!)), builder) && RunTogether(declaration, mapping)
            || CoversGroup(declaration, receiver, path.Targets);
    }

    private bool TargetsBuilder(ScopedOperation receiver, ScopedOperation builder) => receiver.Scope == builder.Scope
        && SameBuilder(receiver.Operation, builder.Operation);

    private bool GroupDeclaresIntent(INamedTypeSymbol group)
    {
        var map = HttpSymbols.ContractMap(group, symbols.Group);
        if (map is null)
        {
            return false;
        }

        var calls = MappingCalls(map).AllCalls().ToArray();
        var mappings = calls.Where(site => IsGroupMapping((IInvocationOperation)site.Operation, group)).ToArray();
        var declarations = calls.Where(site => IsAuthorization((IInvocationOperation)site.Operation)).ToArray();
        return mappings.Length != 0 && mappings.All(mapping => CoversGroupMapping(mapping, declarations));
    }

    private bool IsGroupMapping(IInvocationOperation invocation, INamedTypeSymbol group) =>
        HttpOperations.IsDeclaredBy(invocation, symbols.EndpointMapper) && invocation.TargetMethod.Name == MapGroupEndpoints
        && HttpSymbols.Same(invocation.TargetMethod.TypeArguments[0], group);

    private bool CoversGroupMapping(ScopedOperation mapping, ScopedOperation[] declarations)
    {
        var call = (IInvocationOperation)mapping.Operation;
        var group = HttpOperations.Argument(call, GroupArgument);
        var receiver = mapping.With(group?.Value ?? HttpOperations.Argument(call, EndpointsArgument)!.Value);
        return AuthorizationPaths(receiver, group is null ? [mapping] : []).All(path => declarations.Any(declaration =>
            CoversGroup(declaration, ScopedOrigin(declaration.With(HttpOperations.Receiver((IInvocationOperation)declaration.Operation)!)), path.Targets)));
    }

    private bool CoversGroup(ScopedOperation declaration, ScopedOperation receiver, ScopedOperation[] targets) =>
        targets.Any(target => SelectsRegistration(receiver, target) && RunTogether(declaration, target));

    private bool SelectsRegistration(ScopedOperation receiver, ScopedOperation mapping) => receiver.Identifies(mapping)
        || (receiver.Operation switch
        {
            IConditionalOperation selection => BranchSelects(receiver.With(selection.WhenTrue), mapping)
                || BranchSelects(receiver.With(selection.WhenFalse!), mapping),
            ISwitchExpressionOperation selection => selection.Arms.Any(arm => BranchSelects(receiver.With(arm.Value), mapping)),
            _ => false
        });

    private bool BranchSelects(ScopedOperation branch, ScopedOperation mapping) => branch.Scope == mapping.Scope
        && branch.Syntax.Span.Contains(mapping.Syntax.Span) && SelectsRegistration(ScopedOrigin(branch), mapping);

    private IEnumerable<AuthorizationPath> AuthorizationPaths(ScopedOperation receiver, ScopedOperation[] targets)
    {
        var origin = ScopedOrigin(receiver);
        return origin.Operation switch
        {
            IConditionalOperation selection => AuthorizationPaths(origin.With(selection.WhenTrue), [.. targets, origin])
                .Concat(AuthorizationPaths(origin.With(selection.WhenFalse!), [.. targets, origin])),
            ISwitchExpressionOperation selection => selection.Arms.SelectMany(arm => AuthorizationPaths(origin.With(arm.Value), [.. targets, origin])),
            IInvocationOperation group when IsMapGroup(group) => AuthorizationPaths(origin.With(HttpOperations.Receiver(group)!), [.. targets, origin]),
            _ => [new AuthorizationPath(origin, targets)]
        };
    }

    private readonly struct AuthorizationPath(ScopedOperation root, ScopedOperation[] targets)
    {
        internal ScopedOperation Root { get; } = root;
        internal ScopedOperation[] Targets { get; } = targets;
    }
}
