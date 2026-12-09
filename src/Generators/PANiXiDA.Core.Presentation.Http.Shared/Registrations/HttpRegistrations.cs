using Microsoft.CodeAnalysis;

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
        foreach (var call in calls)
        {
            if (RegistrationBuilder(call) is not { } builder)
            {
                continue;
            }

            var handler = HttpOperations.ResolveLocalValue(HttpOperations.Argument(call, HandlerArgument)?.Value
                ?? HttpOperations.Argument(call, RequestDelegateArgument)!.Value, cancellationToken);
            var conventions = calls.Where(convention => !HttpOperations.SameSyntax(convention, call) && AppliesTo(convention, call));
            var receiver = HttpOperations.Receiver(call);
            var routeGroups = MappedGroups(receiver).ToArray();
            var groupAuthorization = calls.Where(convention => IsAuthorization(convention)
                && RunsWith(convention.Syntax, call.Syntax) && AppliesToGroup(convention, routeGroups, builder));
            yield return new Registration(call, handler, [.. conventions], [.. groupAuthorization]);
        }
    }
}
