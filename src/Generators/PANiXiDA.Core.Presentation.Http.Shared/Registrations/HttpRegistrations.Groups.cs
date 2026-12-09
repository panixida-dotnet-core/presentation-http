using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private const string MapGroupEndpoints = "MapGroupEndpoints";
    private const string GroupArgument = "group";
    private const string EndpointsArgument = "endpoints";

    internal IEnumerable<IInvocationOperation[]> GroupAuthorization(INamedTypeSymbol group)
    {
        var map = HttpSymbols.ContractMap(group, symbols.Group);
        if (map is null)
        {
            yield break;
        }

        var calls = HttpOperations.Invocations(map, symbols.Compilation, cancellationToken).ToArray();
        var authorization = calls.Where(IsAuthorization).ToArray();
        foreach (var call in calls.Where(invocation =>
            HttpOperations.IsDeclaredBy(invocation, symbols.EndpointMapper) && invocation.TargetMethod.Name == MapGroupEndpoints
            && HttpSymbols.Same(invocation.TargetMethod.TypeArguments[0], group)))
        {
            var routeGroups = RouteGroups(call).ToArray();
            yield return [.. authorization.Where(convention => RunsWith(convention.Syntax, call.Syntax)
                && routeGroups.Any(groupRegistration => AppliesTo(convention, groupRegistration)))];
        }
    }

    private IEnumerable<IInvocationOperation> RouteGroups(IInvocationOperation registration)
    {
        var group = HttpOperations.Argument(registration, GroupArgument)?.Value;
        if (group is null)
        {
            yield return registration;
            group = HttpOperations.Argument(registration, EndpointsArgument)!.Value;
        }

        foreach (var mappedGroup in MappedGroups(group))
        {
            yield return mappedGroup;
        }
    }

    private IEnumerable<IInvocationOperation> MappedGroups(IOperation? receiver)
    {
        while (Origin(receiver) is IInvocationOperation mappedGroup && IsMapGroup(mappedGroup))
        {
            yield return mappedGroup;
            receiver = HttpOperations.Receiver(mappedGroup);
        }
    }

    private bool AppliesToGroup(IInvocationOperation convention, IInvocationOperation[] groups, IOperation builder)
    {
        var origin = Origin(HttpOperations.Receiver(convention));
        return origin is IPropertyReferenceOperation property && IsBuilderGroup(property)
            ? SameBuilder(Origin(property.Instance), builder)
            : groups.Any(group => HttpOperations.SameSyntax(origin, group) && RunsWith(convention.Syntax, group.Syntax));
    }

    private bool SameBuilder(IOperation? left, IOperation right)
    {
        if (left is IParameterReferenceOperation first && right is IParameterReferenceOperation second)
        {
            return HttpSymbols.Same(first.Parameter, second.Parameter) && HttpOperations.IsUnmodified(first, cancellationToken);
        }

        return HttpOperations.SameSyntax(left, right);
    }
}
