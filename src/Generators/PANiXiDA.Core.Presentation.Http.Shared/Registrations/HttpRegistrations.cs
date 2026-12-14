using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations(HttpSymbols httpSymbols, CancellationToken token)
{
    private const string HandlerArgument = "handler";
    private const string RequestDelegateArgument = "requestDelegate";

    private readonly HttpSymbols symbols = httpSymbols;
    private readonly CancellationToken cancellationToken = token;
    internal IEnumerable<Registration> ForEndpoint(INamedTypeSymbol endpoint)
    {
        var map = HttpSymbols.ContractMap(endpoint, symbols.Endpoint);
        if (map is null)
        {
            yield break;
        }

        var calls = HttpOperations.Invocations(map, symbols.Compilation, cancellationToken).ToArray();
        var authorization = calls.Where(IsAuthorization).ToArray();
        foreach (var (call, groups) in RouteCalls(calls))
        {
            var handler = HttpOperations.ResolveLocalValue(HandlerValue(call), cancellationToken);
            var conventions = calls.Where(convention => !HttpOperations.SameSyntax(convention, call) && AppliesTo(convention, call));
            var groupAuthorization = groups.Select(path => authorization.Where(convention =>
                AppliesToEndpointGroup(convention, call, path.Builder, path.Targets)).ToArray());
            yield return new Registration(call, handler, [.. conventions], [.. groupAuthorization]);
        }
    }

    internal IEnumerable<PaginationRegistration> PaginationRegistrations(IInvocationOperation[] calls)
    {
        var produces = calls.Where(call => IsMetadata(call, HttpMemberNames.Produces)).ToArray();
        foreach (var (call, _) in RouteCalls(calls))
        {
            var metadata = produces.Where(convention => AppliesTo(convention, call)).SelectMany(convention => ProducedResponses(convention));
            yield return new PaginationRegistration(call, new HttpHandlerValue(HandlerValue(call), []), [.. metadata]);
        }
    }

    internal static IOperation HandlerValue(IInvocationOperation call)
    {
        return (HttpOperations.Argument(call, HandlerArgument) ?? HttpOperations.Argument(call, RequestDelegateArgument))!.Value;
    }

    private IEnumerable<(IInvocationOperation Call, (IOperation Builder, IOperation[] Targets)[] Groups)> RouteCalls(
        IEnumerable<IInvocationOperation> calls)
    {
        foreach (var call in calls.Where(IsRouteRegistration))
        {
            var receiver = HttpOperations.Receiver(call)!;
            var groups = GroupPaths(receiver, []).Select(path => (Builder: EndpointBuilder(path.Root), path.Targets)).ToArray();
            if (HttpSymbols.Same(HttpOperations.Unwrap(receiver)!.Type, symbols.MapBuilder)
                || groups.Any(path => HttpSymbols.Same(path.Builder.Type, symbols.MapBuilder)))
            {
                yield return (call, groups);
            }
        }
    }
}
