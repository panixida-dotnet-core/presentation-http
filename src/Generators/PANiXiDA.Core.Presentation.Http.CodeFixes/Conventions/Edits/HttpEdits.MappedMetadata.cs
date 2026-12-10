using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Authorization;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private const string PatternArgument = "pattern";
    private const string PrefixArgument = "prefix";
    private const string SummaryArgument = "summary";

    private static bool HasStableMappedMetadata(INamedTypeSymbol type, INamedTypeSymbol? contract, HttpSymbols symbols,
        CancellationToken cancellationToken)
    {
        var map = HttpSymbols.ContractMap(type, contract);
        if (map is null || map.DeclaringSyntaxReferences.IsEmpty)
        {
            return false;
        }

        var registrations = new HttpRegistrations(symbols, cancellationToken);
        var routeBuilder = symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointRouteBuilder);
        var conventionBuilder = symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointConventionBuilder);
        var calls = HttpOperations.Invocations(map, symbols.Compilation, cancellationToken).ToArray();
        return calls.All(call => registrations.IsKnownBuilderCall(call) || !PassesBuilder(call))
            && calls.All(call => MappedMetadataArguments(call, symbols, registrations) is { } values
                && values.All(value => IsStableMappedValue(value, map, symbols.MapBuilder, cancellationToken)));

        bool PassesBuilder(IInvocationOperation call)
        {
            return IsBuilder(HttpOperations.Receiver(call)) || call.Arguments.Any(argument => IsBuilder(argument.Value));
        }

        bool IsBuilder(IOperation? operation)
        {
            return HttpOperations.Unwrap(operation)?.Type is INamedTypeSymbol builder
                && (HttpSymbols.Same(builder, routeBuilder) || HttpSymbols.Same(builder, conventionBuilder)
                    || HttpSymbols.Implements(builder, routeBuilder) || HttpSymbols.Implements(builder, conventionBuilder));
        }
    }

    private static IOperation[]? MappedMetadataArguments(IInvocationOperation call, HttpSymbols symbols, HttpRegistrations registrations)
    {
        if (registrations.IsAuthorization(call))
        {
            return HttpAuthorization.Declaration(call) is null ? null : [];
        }

        if (registrations.IsMetadata(call, HttpMemberNames.WithName))
        {
            return [HttpOperations.Argument(call, EndpointNameArgument)!.Value];
        }

        if (registrations.IsMetadata(call, HttpMemberNames.WithSummary))
        {
            return [HttpOperations.Argument(call, SummaryArgument)!.Value];
        }

        if (registrations.IsMetadata(call, HttpMemberNames.WithMetadata))
        {
            return NameMetadataValues(call, symbols, includeEndpointNames: true);
        }

        if (HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions) || HttpOperations.IsDeclaredBy(call, symbols.FallbackExtensions))
        {
            var route = HttpOperations.Argument(call, PatternArgument) ?? HttpOperations.Argument(call, PrefixArgument);
            return route is null ? [] : [route.Value];
        }

        return [];
    }

    internal static bool IsStableMappedValue(IOperation operation, IMethodSymbol map, INamedTypeSymbol? mapBuilder, CancellationToken cancellationToken)
    {
        var value = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (value?.ConstantValue.HasValue == true)
        {
            return true;
        }

        return value is IPropertyReferenceOperation reference
            && HttpSymbols.Same(reference.Property.ContainingType, mapBuilder)
            && reference.Property.Name is HttpMemberNames.Route or HttpMemberNames.Name or HttpMemberNames.Summary
            && HttpOperations.ResolveLocalValue(reference.Instance, cancellationToken) is IParameterReferenceOperation parameter
            && HttpSymbols.Same(parameter.Parameter.ContainingSymbol, map);
    }
}
