using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal sealed partial class HttpRegistrations(HttpSymbols httpSymbols, CancellationToken token)
{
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
        foreach (var call in calls.Where(IsRegistration))
        {
            var handler = HttpOperations.ResolveLocalValue(HttpOperations.Argument(call, "handler")?.Value
                ?? HttpOperations.Argument(call, "requestDelegate")?.Value, cancellationToken);
            var conventions = calls.Where(convention => !HttpOperations.SameSyntax(convention, call) && AppliesTo(convention, call));
            var receiver = HttpOperations.Receiver(call);
            var routeGroups = MappedGroups(receiver).ToArray();
            var builder = BuilderOrigin(receiver);
            var groupAuthorization = calls.Where(convention => IsAuthorization(convention)
                && RunsWith(convention.Syntax, call.Syntax) && AppliesToGroup(convention, routeGroups, builder));
            yield return new Registration(call, handler, [.. conventions], [.. groupAuthorization]);
        }
    }
}
