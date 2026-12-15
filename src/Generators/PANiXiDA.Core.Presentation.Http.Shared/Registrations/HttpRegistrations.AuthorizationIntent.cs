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
        var inspected = new HashSet<Location>();
        var reported = new HashSet<Location>();
        foreach (var mapping in calls.Where(site => IsRouteRegistration((IInvocationOperation)site.Operation)))
        {
            var receiver = mapping.With(HttpOperations.Receiver((IInvocationOperation)mapping.Operation)!);
            var location = mapping.Syntax.GetLocation();
            inspected.Add(location);
            if (AuthorizationPaths(receiver, []).Any(path => MissingIntent(path, mapping, entry, group, declarations))
                && reported.Add(location))
            {
                yield return location;
            }
        }

        foreach (var location in MissingSourceAuthorization(endpoint, entry, group, inspected).Where(reported.Add))
        {
            yield return location;
        }
    }

    private bool MissingIntent(AuthorizationPath path, ScopedOperation mapping, MappingScope entry, INamedTypeSymbol? group,
        ScopedOperation[] declarations)
    {
        var builder = path.Root;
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
            || TargetsBuilderGroup(receiver, builder) && RunTogether(declaration, mapping)
            || CoversGroup(declaration, receiver, mapping, path.Targets);
    }

    private bool TargetsBuilderGroup(ScopedOperation receiver, ScopedOperation builder) =>
        receiver.Operation is IPropertyReferenceOperation property && IsBuilderGroup(property)
        && TargetsBuilder(ScopedOrigin(receiver.With(property.Instance!)), builder);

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

    private bool CoversGroupMapping(ScopedOperation mapping, ScopedOperation[] declarations)
    {
        var call = (IInvocationOperation)mapping.Operation;
        var group = HttpOperations.Argument(call, GroupArgument);
        var receiver = mapping.With(group?.Value ?? HttpOperations.Argument(call, EndpointsArgument)!.Value);
        return AuthorizationPaths(receiver, group is null ? [mapping] : []).All(path => declarations.Any(declaration =>
            CoversGroup(declaration, ScopedOrigin(declaration.With(HttpOperations.Receiver((IInvocationOperation)declaration.Operation)!)), mapping, path.Targets)));
    }

    private bool CoversGroup(ScopedOperation declaration, ScopedOperation receiver, ScopedOperation mapping, ScopedOperation[] targets) =>
        targets.Any(target => SelectsRegistration(receiver, target)
            && (RunTogether(declaration, target) || RunTogether(declaration, mapping)));

    private bool SelectsRegistration(ScopedOperation receiver, ScopedOperation mapping) => receiver.Identifies(mapping)
        || (receiver.Operation switch
        {
            IConditionalOperation selection => SelectedRegistrationMatches(ConditionalValues(receiver, selection), mapping),
            ISwitchExpressionOperation selection => SelectedRegistrationMatches(SwitchValues(receiver, selection), mapping),
            ICoalesceOperation coalesce => SelectedRegistrationMatches(CoalescedValues(receiver, coalesce), mapping),
            IInvocationOperation invocation => SelectsHelperResult(receiver, invocation, mapping),
            _ => false
        });

    private bool SelectedRegistrationMatches(ScopedOperation[] operands, ScopedOperation mapping) => operands.Length == 1
            ? SelectsRegistration(ScopedOrigin(operands[0]), mapping)
            : operands.Any(operand => BranchSelects(operand, mapping));

    private bool SelectsHelperResult(ScopedOperation receiver, IInvocationOperation invocation, ScopedOperation mapping) =>
        receiver.Scope.Helpers.TryGetValue(invocation.Syntax.Span, out var helpers)
        && ResultScopes(helpers).Any(helper => ReturnsRegistration(helper, mapping));

    private bool ReturnsRegistration(MappingScope helper, ScopedOperation mapping)
    {
        var values = ReachableReturnedValues(helper).ToArray();
        var matching = values.Where(value => SelectsRegistration(ScopedOrigin(value), mapping)).ToArray();
        return matching.Length > 0 && (matching.Length == values.Length
            || ProjectSyntax(mapping, helper) is { } projected && matching.Any(value => RunsWith(value.Syntax, projected)));
    }

    private bool BranchSelects(ScopedOperation branch, ScopedOperation mapping) =>
        ProjectSyntax(mapping, branch.Scope) is { } projected && branch.Syntax.Span.Contains(projected.Span)
        && SelectsRegistration(ScopedOrigin(branch), mapping);

    private IEnumerable<AuthorizationPath> AuthorizationPaths(ScopedOperation receiver, ScopedOperation[] targets)
    {
        var origin = ScopedOrigin(receiver);
        return origin.Operation switch
        {
            IConditionalOperation selection => ConditionalValues(origin, selection).SelectMany(operand => AuthorizationPaths(operand, [.. targets, origin])),
            ISwitchExpressionOperation selection => SwitchValues(origin, selection).SelectMany(operand => AuthorizationPaths(operand, [.. targets, origin])),
            ICoalesceOperation coalesce => CoalescedValues(origin, coalesce).SelectMany(operand => AuthorizationPaths(operand, [.. targets, origin])),
            IInvocationOperation group when IsMapGroup(group) => AuthorizationPaths(origin.With(HttpOperations.Receiver(group)!), [.. targets, origin]),
            IInvocationOperation => ReturnedBuilderPaths(origin, targets),
            IPropertyReferenceOperation property when IsBuilderGroup(property) => AuthorizationPaths(origin.With(property.Instance!), targets),
            _ => [new AuthorizationPath(origin, targets)]
        };
    }

    private IEnumerable<AuthorizationPath> ReturnedBuilderPaths(ScopedOperation origin, ScopedOperation[] targets)
    {
        var values = FactoryValues(origin).ToArray();
        return values.Length == 0 ? [new AuthorizationPath(origin, targets)]
            : values.SelectMany(value => AuthorizationPaths(value, [.. targets, origin]));
    }

    private readonly struct AuthorizationPath(ScopedOperation root, ScopedOperation[] targets)
    {
        internal ScopedOperation Root { get; } = root;
        internal ScopedOperation[] Targets { get; } = targets;
    }
}
