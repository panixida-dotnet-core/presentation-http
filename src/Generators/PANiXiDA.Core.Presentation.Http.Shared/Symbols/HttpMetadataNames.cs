namespace PANiXiDA.Core.Presentation.Http.Shared;

internal static class HttpMetadataNames
{
    internal const string NamespaceSeparator = ".";
    internal const char NamespaceSeparatorChar = '.';
    internal const string GlobalNamespacePrefix = "global::";

    private const string PresentationHttpNamespace = "PANiXiDA.Core.Presentation.Http";
    private const string EndpointNamespace = PresentationHttpNamespace + NamespaceSeparator + "Endpoints";
    private const string ApplicationNamespace = "PANiXiDA.Core.Application";
    private const string PaginationNamespace = ApplicationNamespace + NamespaceSeparator + "Querying.Pagination";
    private const string AspNetBuilderNamespace = "Microsoft.AspNetCore.Builder";
    private const string AspNetHttpNamespace = "Microsoft.AspNetCore.Http";
    internal const string AspNetHttpMetadataNamespace = AspNetHttpNamespace + NamespaceSeparator + "Metadata";
    internal const string AspNetHttpResultsNamespace = AspNetHttpNamespace + NamespaceSeparator + "HttpResults";
    internal const string DependencyInjectionNamespace = "Microsoft.Extensions.DependencyInjection";
    private const string TasksNamespace = "System.Threading.Tasks";

    internal const string ActivatorUtilitiesConstructorAttribute = DependencyInjectionNamespace + NamespaceSeparator + "ActivatorUtilitiesConstructorAttribute";
    internal const string ApiVersionSet = "Asp.Versioning.Builder.ApiVersionSet";
    internal const string AsParametersAttribute = AspNetHttpNamespace + NamespaceSeparator + "AsParametersAttribute";
    internal const string AuthorizationEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "AuthorizationEndpointConventionBuilderExtensions";
    internal const string AuthorizeAttribute = "Microsoft.AspNetCore.Authorization.AuthorizeAttribute";
    internal const string CookieRedirectEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "CookieRedirectEndpointConventionBuilderExtensions";
    internal const string CorsEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "CorsEndpointConventionBuilderExtensions";
    internal const string Endpoint = EndpointNamespace + NamespaceSeparator + "IEndpoint";
    internal const string EndpointFilterExtensions = AspNetHttpNamespace + NamespaceSeparator + "EndpointFilterExtensions";
    internal const string EndpointGroup = EndpointNamespace + NamespaceSeparator + "IEndpointGroup";
    internal const string EndpointMapBuilder = EndpointNamespace + NamespaceSeparator + "EndpointMapBuilder";
    internal const string EndpointMapper = EndpointNamespace + NamespaceSeparator + "EndpointMapper";
    internal const string EndpointRegistry = EndpointNamespace + NamespaceSeparator + "EndpointRegistry";
    internal const string EndpointRouteBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "EndpointRouteBuilderExtensions";
    internal const string FallbackEndpointRouteBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "FallbackEndpointRouteBuilderExtensions";
    internal const string FromKeyedServicesAttribute = DependencyInjectionNamespace + NamespaceSeparator + "FromKeyedServicesAttribute";
    internal const string FromServiceMetadata = AspNetHttpMetadataNamespace + NamespaceSeparator + "IFromServiceMetadata";
    internal const string GenericEndpoint = EndpointNamespace + NamespaceSeparator + "IEndpoint`1";
    internal const string GenericLogger = "Microsoft.Extensions.Logging.ILogger`1";
    internal const string HttpLoggingEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "HttpLoggingEndpointConventionBuilderExtensions";
    internal const string HttpMetricsEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "HttpMetricsEndpointConventionBuilderExtensions";
    internal const string HttpResult = AspNetHttpNamespace + NamespaceSeparator + "IResult";
    internal const string IEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "IEndpointConventionBuilderExtensions";
    internal const string InternalsVisibleToAttribute = "System.Runtime.CompilerServices.InternalsVisibleToAttribute";
    internal const string MapperAttribute = "Riok.Mapperly.Abstractions.MapperAttribute";
    internal const string Mediator = ApplicationNamespace + NamespaceSeparator + "Messaging.Mediator.IMediator";
    internal const string OpenApiRouteHandlerBuilderExtensions = AspNetHttpNamespace + NamespaceSeparator + "OpenApiRouteHandlerBuilderExtensions";
    internal const string OutputCacheConventionBuilderExtensions = DependencyInjectionNamespace + NamespaceSeparator + "OutputCacheConventionBuilderExtensions";
    internal const string PaginationParameters = PaginationNamespace + NamespaceSeparator + "PaginationParameters";
    internal const string PaginationResult = PaginationNamespace + NamespaceSeparator + "PaginationResult`1";
    internal const string RateLimiterEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "RateLimiterEndpointConventionBuilderExtensions";
    internal const string RequestTimeoutsIEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "RequestTimeoutsIEndpointConventionBuilderExtensions";
    internal const string ResultHttpMapper = PresentationHttpNamespace + NamespaceSeparator + "Helpers.ResultHttpMapper";
    internal const string Results = AspNetHttpNamespace + NamespaceSeparator + "Results";
    internal const string RouteShortCircuitEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "RouteShortCircuitEndpointConventionBuilderExtensions";
    internal const string RoutingEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "RoutingEndpointConventionBuilderExtensions";
    internal const string ServiceCollectionDescriptorExtensions = DependencyInjectionNamespace + NamespaceSeparator + "Extensions.ServiceCollectionDescriptorExtensions";
    internal const string ServiceCollectionServiceExtensions = DependencyInjectionNamespace + NamespaceSeparator + "ServiceCollectionServiceExtensions";
    internal const string ServiceKeyAttribute = DependencyInjectionNamespace + NamespaceSeparator + "ServiceKeyAttribute";
    internal const string SetsRequiredMembersAttribute = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";
    internal const string Task = TasksNamespace + NamespaceSeparator + "Task";
    internal const string TaskOfValue = TasksNamespace + NamespaceSeparator + "Task`1";
    internal const string TypedOk = AspNetHttpResultsNamespace + NamespaceSeparator + "Ok";
    internal const string TypedOkOfValue = AspNetHttpResultsNamespace + NamespaceSeparator + "Ok`1";
    internal const string TypedResults = AspNetHttpNamespace + NamespaceSeparator + "TypedResults";
    internal const string ValidationEndpointConventionBuilderExtensions = AspNetBuilderNamespace + NamespaceSeparator + "ValidationEndpointConventionBuilderExtensions";
    internal const string ValueHttpResult = AspNetHttpNamespace + NamespaceSeparator + "IValueHttpResult`1";
    internal const string ValueTask = TasksNamespace + NamespaceSeparator + "ValueTask";
    internal const string ValueTaskOfValue = TasksNamespace + NamespaceSeparator + "ValueTask`1";
}
