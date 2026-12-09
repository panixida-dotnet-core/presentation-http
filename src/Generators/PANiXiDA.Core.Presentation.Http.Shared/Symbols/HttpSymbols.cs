using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal sealed class HttpSymbols(Compilation compilation)
{
    internal Compilation Compilation { get; } = compilation;
    internal INamedTypeSymbol? Endpoint { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.Endpoint);
    internal INamedTypeSymbol? GenericEndpoint { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.GenericEndpoint);
    internal INamedTypeSymbol? Group { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointGroup);
    internal INamedTypeSymbol? MapBuilder { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointMapBuilder);
    internal INamedTypeSymbol? EndpointMapper { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointMapper);
    internal INamedTypeSymbol? EndpointNameMetadata { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointNameMetadata);
    internal INamedTypeSymbol? RouteNameMetadata { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.RouteNameMetadata);
    internal INamedTypeSymbol? RouteExtensions { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointRouteBuilderExtensions);
    internal INamedTypeSymbol? FallbackExtensions { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.FallbackEndpointRouteBuilderExtensions);
    internal INamedTypeSymbol? EndpointFilters { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointFilterExtensions);
    internal INamedTypeSymbol? OpenApiExtensions { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.OpenApiRouteHandlerBuilderExtensions);
    internal INamedTypeSymbol? ConventionExtensions { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.RoutingEndpointConventionBuilderExtensions);
    internal INamedTypeSymbol? VersioningExtensions { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.ApiVersionSet)?.ContainingAssembly
        .GetTypeByMetadataName(HttpMetadataNames.IEndpointConventionBuilderExtensions);
    internal INamedTypeSymbol? AuthorizationExtensions { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.AuthorizationEndpointConventionBuilderExtensions);
    internal INamedTypeSymbol?[] MiddlewareConventionExtensions { get; } =
    [
        compilation.GetTypeByMetadataName(HttpMetadataNames.CookieRedirectEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.CorsEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.HttpLoggingEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.HttpMetricsEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.RateLimiterEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.RequestTimeoutsIEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.RouteShortCircuitEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.ValidationEndpointConventionBuilderExtensions),
        compilation.GetTypeByMetadataName(HttpMetadataNames.OutputCacheConventionBuilderExtensions)
    ];
    internal INamedTypeSymbol? TypedResults { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.TypedResults);
    internal INamedTypeSymbol? Results { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.Results);
    internal INamedTypeSymbol? ResultMapper { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.ResultHttpMapper);
    internal INamedTypeSymbol? MapperAttribute { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.MapperAttribute);
    internal INamedTypeSymbol? Mediator { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.Mediator);
    internal INamedTypeSymbol? FromServiceMetadata { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.FromServiceMetadata);
    internal INamedTypeSymbol? FromKeyedServices { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.FromKeyedServicesAttribute);
    internal INamedTypeSymbol? PageParameters { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.PaginationParameters);
    internal INamedTypeSymbol? PageResult { get; } = compilation.GetTypeByMetadataName(HttpMetadataNames.PaginationResult);

    internal static bool Same(ISymbol? left, ISymbol? right)
    {
        return left is not null && SymbolEqualityComparer.Default.Equals(left, right);
    }

    internal static bool Implements(INamedTypeSymbol type, INamedTypeSymbol? contract)
    {
        return type.AllInterfaces.Any(candidate => Same(candidate.OriginalDefinition, contract));
    }

    internal static bool IsConcrete(INamedTypeSymbol type)
    {
        return type is { TypeKind: TypeKind.Class, IsAbstract: false } or { TypeKind: TypeKind.Struct, IsRefLikeType: false };
    }

    internal static bool IsMapperMethod(IMethodSymbol method, INamedTypeSymbol endpoint)
    {
        var mapper = method.ContainingType;
        return mapper.Name.EndsWith(HttpConventions.MapperSuffix, StringComparison.Ordinal)
            && Same(mapper.ContainingAssembly, endpoint.ContainingAssembly)
            && Same(mapper.ContainingNamespace, endpoint.ContainingNamespace)
            && mapper.DeclaringSyntaxReferences.Any(part => endpoint.DeclaringSyntaxReferences.Any(owner =>
                HttpConventions.Directory(part.SyntaxTree.FilePath) == HttpConventions.Directory(owner.SyntaxTree.FilePath)));
    }

    internal bool IsMapper(INamedTypeSymbol type)
    {
        return type.GetAttributes().Any(attribute => Same(attribute.AttributeClass, MapperAttribute));
    }

    internal INamedTypeSymbol? EndpointGroup(INamedTypeSymbol type)
    {
        return SingleOrDefaultIfUnique(type.AllInterfaces.Where(contract => Same(contract.OriginalDefinition, GenericEndpoint))
            .Select(contract => contract.TypeArguments[0]).OfType<INamedTypeSymbol>());
    }

    internal static IPropertySymbol? ContractProperty(INamedTypeSymbol type, INamedTypeSymbol? contract, string name)
    {
        var property = contract?.GetMembers(name).OfType<IPropertySymbol>().FirstOrDefault();
        return property is null ? null : type.FindImplementationForInterfaceMember(property) as IPropertySymbol;
    }

    internal static IMethodSymbol? ContractMap(INamedTypeSymbol type, INamedTypeSymbol? contract)
    {
        var method = contract?.GetMembers(HttpMemberNames.Map).OfType<IMethodSymbol>().FirstOrDefault();
        return method is not null && type.FindImplementationForInterfaceMember(method) is IMethodSymbol map
            ? MethodImplementation(map) : null;
    }

    internal static IMethodSymbol MethodImplementation(IMethodSymbol method)
    {
        return method.PartialImplementationPart ?? method.OriginalDefinition.PartialImplementationPart ?? method;
    }

    internal static IMethodSymbol MethodDefinition(IMethodSymbol method)
    {
        var definition = method.OriginalDefinition;
        return definition.PartialDefinitionPart ?? definition;
    }

    internal static T? SingleOrDefaultIfUnique<T>(IEnumerable<T> candidates) where T : class
    {
        using var enumerator = candidates.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return null;
        }

        var result = enumerator.Current;
        return enumerator.MoveNext() ? null : result;
    }
}
