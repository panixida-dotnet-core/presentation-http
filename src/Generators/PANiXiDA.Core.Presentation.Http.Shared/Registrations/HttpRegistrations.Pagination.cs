using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    internal IEnumerable<PaginationRegistration> ScopedPaginationRegistrations(INamedTypeSymbol endpoint)
    {
        var map = HttpSymbols.ContractMap(endpoint, symbols.Endpoint);
        if (map is null)
        {
            yield break;
        }

        var calls = MappingCalls(map).AllCalls().ToArray();
        var produces = calls.Where(site => IsMetadata((IInvocationOperation)site.Operation, HttpMemberNames.Produces)).ToArray();
        foreach (var mapping in calls.Where(site => IsRouteRegistration((IInvocationOperation)site.Operation)))
        {
            var call = (IInvocationOperation)mapping.Operation;
            var receiver = mapping.With(HttpOperations.Receiver(call)!);
            if (AuthorizationPaths(receiver, []).Any(path => HttpSymbols.Same(ScopedEndpointBuilder(path.Root).Operation.Type, symbols.MapBuilder)))
            {
                var metadata = produces.Where(site => ProducesForRegistration(site, mapping)).Select(site => (IInvocationOperation)site.Operation);
                yield return new PaginationRegistration(call, ScopedOrigin(mapping.With(HandlerValue(call))).Operation, [.. metadata]);
            }
        }
    }

    private bool ProducesForRegistration(ScopedOperation produces, ScopedOperation mapping)
    {
        var receiver = produces.With(HttpOperations.Receiver((IInvocationOperation)produces.Operation)!);
        return SelectsRegistration(ScopedOrigin(receiver), mapping) && RunTogether(produces, mapping);
    }

    internal readonly struct PaginationRegistration(IInvocationOperation call, IOperation handler, IInvocationOperation[] produces)
    {
        internal IInvocationOperation Call { get; } = call;
        internal IOperation Handler { get; } = handler;
        internal IInvocationOperation[] Produces { get; } = produces;
    }
}
