using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal sealed class HttpSymbols(Compilation compilation)
{
    private const string Endpoints = "PANiXiDA.Core.Presentation.Http.Endpoints.";
    private const string Pagination = "PANiXiDA.Core.Application.Querying.Pagination.";
    private const string Builder = "Microsoft.AspNetCore.Builder.";
    private const string Http = "Microsoft.AspNetCore.Http.";

    internal Compilation Compilation { get; } = compilation;
    internal INamedTypeSymbol? Endpoint { get; } = compilation.GetTypeByMetadataName(Endpoints + "IEndpoint");
    internal INamedTypeSymbol? GenericEndpoint { get; } = compilation.GetTypeByMetadataName(Endpoints + "IEndpoint`1");
    internal INamedTypeSymbol? Group { get; } = compilation.GetTypeByMetadataName(Endpoints + "IEndpointGroup");
    internal INamedTypeSymbol? MapBuilder { get; } = compilation.GetTypeByMetadataName(Endpoints + "EndpointMapBuilder");
    internal INamedTypeSymbol? EndpointMapper { get; } = compilation.GetTypeByMetadataName(Endpoints + "EndpointMapper");
    internal INamedTypeSymbol? RouteExtensions { get; } = compilation.GetTypeByMetadataName(Builder + "EndpointRouteBuilderExtensions");
    internal INamedTypeSymbol? FallbackExtensions { get; } = compilation.GetTypeByMetadataName(Builder + "FallbackEndpointRouteBuilderExtensions");
    internal INamedTypeSymbol? EndpointFilters { get; } = compilation.GetTypeByMetadataName(Http + "EndpointFilterExtensions");
    internal INamedTypeSymbol? OpenApiExtensions { get; } = compilation.GetTypeByMetadataName(Http + "OpenApiRouteHandlerBuilderExtensions");
    internal INamedTypeSymbol? ConventionExtensions { get; } = compilation.GetTypeByMetadataName(Builder + "RoutingEndpointConventionBuilderExtensions");
    internal INamedTypeSymbol? VersioningExtensions { get; } = compilation.GetTypeByMetadataName("Asp.Versioning.Builder.ApiVersionSet")?.ContainingAssembly
        .GetTypeByMetadataName(Builder + "IEndpointConventionBuilderExtensions");
    internal INamedTypeSymbol? AuthorizationExtensions { get; } = compilation.GetTypeByMetadataName(Builder + "AuthorizationEndpointConventionBuilderExtensions");
    internal INamedTypeSymbol?[] MiddlewareConventionExtensions { get; } =
    [
        compilation.GetTypeByMetadataName(Builder + "CookieRedirectEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName(Builder + "CorsEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName(Builder + "HttpLoggingEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName(Builder + "HttpMetricsEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName(Builder + "RateLimiterEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName(Builder + "RequestTimeoutsIEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName(Builder + "RouteShortCircuitEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName(Builder + "ValidationEndpointConventionBuilderExtensions"),
        compilation.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.OutputCacheConventionBuilderExtensions")
    ];
    internal INamedTypeSymbol? TypedResults { get; } = compilation.GetTypeByMetadataName(Http + "TypedResults");
    internal INamedTypeSymbol? Results { get; } = compilation.GetTypeByMetadataName(Http + "Results");
    internal INamedTypeSymbol? ResultMapper { get; } = compilation.GetTypeByMetadataName("PANiXiDA.Core.Presentation.Http.Helpers.ResultHttpMapper");
    internal INamedTypeSymbol? MapperAttribute { get; } = compilation.GetTypeByMetadataName("Riok.Mapperly.Abstractions.MapperAttribute");
    internal INamedTypeSymbol? Mediator { get; } = compilation.GetTypeByMetadataName("PANiXiDA.Core.Application.Messaging.Mediator.IMediator");
    internal INamedTypeSymbol? FromServiceMetadata { get; } = compilation.GetTypeByMetadataName(Http + "Metadata.IFromServiceMetadata");
    internal INamedTypeSymbol? FromKeyedServices { get; } = compilation.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.FromKeyedServicesAttribute");
    internal INamedTypeSymbol? PageParameters { get; } = compilation.GetTypeByMetadataName(Pagination + "PaginationParameters");
    internal INamedTypeSymbol? PageResult { get; } = compilation.GetTypeByMetadataName(Pagination + "PaginationResult`1");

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
        return mapper.Name.EndsWith("Mapper", StringComparison.Ordinal)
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
        var method = contract?.GetMembers("Map").OfType<IMethodSymbol>().FirstOrDefault();
        return method is null ? null : type.FindImplementationForInterfaceMember(method) as IMethodSymbol;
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
