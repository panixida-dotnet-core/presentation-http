using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    internal IEnumerable<PaginationRegistration> ScopedPaginationRegistrations(INamedTypeSymbol endpoint, Action<Location, bool> markReachability)
    {
        var map = HttpSymbols.ContractMap(endpoint, symbols.Endpoint);
        if (map is null)
        {
            yield break;
        }

        var scopes = SourceInvocationScopes(endpoint, MappingCalls(map)).Values.SelectMany(invocations => invocations).ToArray();
        var calls = scopes.SelectMany(scope => scope.Calls).ToArray();
        var mappings = calls.Where(site => IsRouteRegistration((IInvocationOperation)site.Operation)).ToArray();
        MarkPaginationReachability(scopes, mappings, markReachability);
        var produces = calls.Where(site => IsMetadata((IInvocationOperation)site.Operation, HttpMemberNames.Produces)).ToArray();
        foreach (var mapping in mappings)
        {
            var call = (IInvocationOperation)mapping.Operation;
            var receiver = mapping.With(HttpOperations.Receiver(call)!);
            if (AuthorizationPaths(receiver, []).Any(path => HttpSymbols.Same(path.Root.Operation.Type, symbols.MapBuilder)))
            {
                var metadata = produces.Where(site => ProducesForRegistration(site, mapping))
                    .SelectMany(site => ProducedResponses((IInvocationOperation)site.Operation, site.Scope));
                var handler = ResolveHandlerValue(mapping.With(HandlerValue(call)));
                yield return new PaginationRegistration(call, handler, [.. metadata]);
            }
        }
    }

    private void MarkPaginationReachability(MappingScope[] scopes, ScopedOperation[] mappings, Action<Location, bool> markReachability)
    {
        var reachable = new HashSet<Location>(mappings.Select(mapping => mapping.Syntax.GetLocation()));
        var candidates = scopes.SelectMany(MappingBodies).Distinct()
            .SelectMany(body => HttpOperations.BoundInvocations(body)).Where(IsRouteRegistration)
            .Select(call => call.Syntax.GetLocation()).Distinct();
        foreach (var location in candidates)
        {
            markReachability(location, reachable.Contains(location));
        }
    }

    private HttpHandlerValue ResolveHandlerValue(ScopedOperation expression)
    {
        var value = ScopedOrigin(expression);
        var returned = value.Operation is IInvocationOperation { Type.TypeKind: TypeKind.Delegate }
            ? FactoryValues(value).Where(returned => HttpOperations.Unwrap(returned.Operation) is not IThrowOperation).ToArray() : [];
        Func<IEnumerable<HttpHandlerValue>>? returns = returned.Length == 0 ? null : () => returned.Select(ResolveHandlerValue);
        return new HttpHandlerValue(value.Operation, value.Scope.MethodPath(), operand => ResolveHandlerValue(value.With(operand)), value.Scope, returns);
    }

    private bool ProducesForRegistration(ScopedOperation produces, ScopedOperation mapping)
    {
        var receiver = produces.With(HttpOperations.Receiver((IInvocationOperation)produces.Operation)!);
        return SelectsRegistration(ScopedOrigin(receiver), mapping) && RunTogether(produces, mapping);
    }

    private IEnumerable<PaginationResponse> ProducedResponses(IInvocationOperation call, MappingScope? scope = null)
    {
        var status = HttpOperations.Argument(call, HttpMemberNames.StatusCodeParameter)!.Value;
        var isOk = HttpOperations.BoundConstant(status, operand => scope is null ? operand : BoundMappingOperand(scope, operand)).Value
            is HttpConventions.OkStatusCode;
        var path = scope?.MethodPath() ?? [];
        var responses = call.TargetMethod.TypeArguments.Select(type => new PaginationResponse(HttpTypeArguments.Bind(type, symbols.Compilation, path), isOk));
        if (HttpOperations.Argument(call, HttpMemberNames.ResponseTypeParameter) is { } argument
            && PaginationValue(argument.Value, scope) is { Operation: ITypeOfOperation typeOf, Path: var responsePath })
        {
            return responses.Append(new PaginationResponse(HttpTypeArguments.Bind(typeOf.TypeOperand, symbols.Compilation, responsePath), isOk));
        }

        return responses;
    }

    private (IOperation Operation, IMethodSymbol[] Path) PaginationValue(IOperation operand, MappingScope? scope)
    {
        if (scope is null)
        {
            return (HttpOperations.Unwrap(operand)!, []);
        }

        var value = ScopedOrigin(new ScopedOperation(scope, operand));
        return (value.Operation, value.Scope.MethodPath());
    }

    internal readonly struct PaginationResponse(ITypeSymbol type, bool isOk)
    {
        internal ITypeSymbol Type { get; } = type;
        internal bool IsOk { get; } = isOk;
    }

    internal readonly struct PaginationRegistration(IInvocationOperation call, HttpHandlerValue handler, PaginationResponse[] produces)
    {
        internal IInvocationOperation Call { get; } = call;
        internal HttpHandlerValue Handler { get; } = handler;
        internal PaginationResponse[] Produces { get; } = produces;
    }
}
