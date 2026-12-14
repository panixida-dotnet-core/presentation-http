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
        foreach (var call in calls.Where(invocation => IsGroupMapping(invocation, group)))
        {
            var groupArgument = HttpOperations.Argument(call, GroupArgument);
            var receiver = groupArgument?.Value ?? HttpOperations.Argument(call, EndpointsArgument)!.Value;
            foreach (var (_, targets) in GroupPaths(receiver, groupArgument is null ? [call] : []))
            {
                yield return [.. authorization.Where(convention => AppliesToRouteGroup(convention, call, targets))];
            }
        }
    }

    private bool IsGroupMapping(IInvocationOperation invocation, INamedTypeSymbol group) =>
        HttpOperations.IsDeclaredBy(invocation, symbols.EndpointMapper) && invocation.TargetMethod.Name == MapGroupEndpoints
        && HttpSymbols.Same(invocation.TargetMethod.TypeArguments[0], group);

    private IEnumerable<(IOperation Root, IOperation[] Targets)> GroupPaths(IOperation receiver, IOperation[] targets)
    {
        return Origin(receiver) switch
        {
            IConditionalOperation selection => GroupPaths(selection.WhenTrue, [.. targets, selection])
                .Concat(GroupPaths(selection.WhenFalse!, [.. targets, selection])),
            ISwitchExpressionOperation selection => selection.Arms.SelectMany(arm => GroupPaths(arm.Value, [.. targets, selection])),
            IInvocationOperation group when IsMapGroup(group) => GroupPaths(HttpOperations.Receiver(group)!, [.. targets, group]),
            var root => [(root!, targets)]
        };
    }

    private bool AppliesToRouteGroup(IInvocationOperation convention, IInvocationOperation mapping, IOperation[] targets)
    {
        var receiver = HttpOperations.Receiver(convention);
        var runsWithMapping = RunsWith(convention.Syntax, mapping.Syntax);
        return targets.Any(target =>
            (target is IInvocationOperation group ? OriginatesAt(receiver, group) : HttpOperations.SameSyntax(Origin(receiver), target))
            && RunsWith(convention.Syntax, target.Syntax)
            && (runsWithMapping || convention.Syntax.Span.Contains(target.Syntax.Span)));
    }

    private bool AppliesToEndpointGroup(IInvocationOperation convention, IInvocationOperation mapping, IOperation builder, IOperation[] targets)
    {
        var origin = Origin(HttpOperations.Receiver(convention));
        return origin is IPropertyReferenceOperation property && IsBuilderGroup(property)
            ? RunsWith(convention.Syntax, mapping.Syntax) && SameBuilder(Origin(property.Instance), builder)
            : AppliesToRouteGroup(convention, mapping, targets);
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
