using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;

internal static class HttpRules
{
    private const string GroupLayoutTitle = "Place the HTTP group at its feature root";
    private const string GroupLayoutMessage = "Use namespace '{1}' for HTTP group '{0}' and place authored declarations in the matching project folder";

    private const string GroupTypeNameTitle = "Name the HTTP group after its feature";
    private const string GroupTypeNameMessage = "Rename HTTP group '{0}' to '{1}'";

    private const string GroupNameTitle = "Use the feature name as HTTP group metadata";
    private const string GroupNameMessage = "Make '{0}.Name' a statically known string equal to '{1}' after checking OpenAPI tags and version metadata";

    private const string GroupPropertyTitle = "Expose read-only HTTP group metadata";
    private const string GroupPropertyMessage = "Expose '{0}.{1}' as one public get-only instance property";

    private const string EndpointLayoutTitle = "Place the HTTP endpoint under its group";
    private const string EndpointLayoutMessage = "Place '{0}' in a {1} or {2} scenario namespace under its single IEndpoint<TGroup> feature root and match authored folders to the namespace";

    private const string EndpointSuffixTitle = "Use the Endpoint suffix";
    private const string EndpointSuffixMessage = "Declare '{0}' as a non-generic endpoint class with a name ending in 'Endpoint'";

    private const string SealedTitle = "Seal the concrete HTTP type";
    private const string SealedMessage = "Seal concrete HTTP type '{0}'";

    private const string MapperSuffixTitle = "Use the Mapper suffix";
    private const string MapperSuffixMessage = "Declare '{0}' as a non-generic Mapperly class with a name ending in 'Mapper'";

    private const string RequestSuffixTitle = "Use the Request suffix";
    private const string RequestSuffixMessage = "Rename HTTP input '{0}' to end with 'Request' and account for its OpenAPI schema name";

    private const string ResponseSuffixTitle = "Use the Response suffix";
    private const string ResponseSuffixMessage = "Rename HTTP output '{0}' to end with 'Response' and account for its OpenAPI schema name";

    private const string ColocationTitle = "Keep HTTP scenario components together";
    private const string ColocationMessage = "Place '{0}' in the namespace of '{1}' and keep authored declarations in the same scenario folder";

    private const string CreatedRouteTitle = "Use a typed endpoint name for CreatedAtRoute";
    private const string CreatedRouteMessage = "Pass routeName: new <Target>Endpoint().Name for the registered destination";

    private const string MediatorMappingTitle = "Map mediator messages in their HTTP scenario";
    private const string MediatorMappingMessage = "Pass the message to '{0}' directly from a mapper in the endpoint's scenario";

    private const string MetadataFormatTitle = "Use the HTTP metadata format";
    private const string MetadataFormatMessage = "Write '{0}.{1}' as {2} and account for the published HTTP contract";

    private const string AuthorizationTitle = "Declare authorization for the HTTP registration";
    private const string AuthorizationMessage = "Declare RequireAuthorization or AllowAnonymous on this registration or its group";

    private const string DuplicateAuthorizationTitle = "Reuse the HTTP authorization declaration";
    private const string DuplicateAuthorizationMessage = "Remove the redundant '{0}' declaration after checking the effective policy";

    private const string PaginationTitle = "Match HTTP pagination input, metadata and body";
    private const string PaginationMessage = "{0}";

    private const string FeatureVisibilityTitle = "Keep HTTP feature types internal";
    private const string FeatureVisibilityMessage = "Declare HTTP feature type '{0}' as internal";

    internal static readonly DiagnosticDescriptor GroupLayout = Create(
        HttpDiagnosticIds.GroupLayout, GroupLayoutTitle, GroupLayoutMessage);
    internal static readonly DiagnosticDescriptor GroupTypeName = Create(
        HttpDiagnosticIds.GroupTypeName, GroupTypeNameTitle, GroupTypeNameMessage);
    internal static readonly DiagnosticDescriptor GroupName = Create(
        HttpDiagnosticIds.GroupName, GroupNameTitle, GroupNameMessage);
    internal static readonly DiagnosticDescriptor GroupProperty = Create(
        HttpDiagnosticIds.GroupProperty, GroupPropertyTitle, GroupPropertyMessage);
    internal static readonly DiagnosticDescriptor EndpointLayout = Create(
        HttpDiagnosticIds.EndpointLayout, EndpointLayoutTitle, EndpointLayoutMessage);
    internal static readonly DiagnosticDescriptor EndpointSuffix = Create(
        HttpDiagnosticIds.EndpointSuffix, EndpointSuffixTitle, EndpointSuffixMessage);
    internal static readonly DiagnosticDescriptor Sealed = Create(
        HttpDiagnosticIds.Sealed, SealedTitle, SealedMessage);
    internal static readonly DiagnosticDescriptor MapperSuffix = Create(
        HttpDiagnosticIds.MapperSuffix, MapperSuffixTitle, MapperSuffixMessage);
    internal static readonly DiagnosticDescriptor RequestSuffix = Create(
        HttpDiagnosticIds.RequestSuffix, RequestSuffixTitle, RequestSuffixMessage);
    internal static readonly DiagnosticDescriptor ResponseSuffix = Create(
        HttpDiagnosticIds.ResponseSuffix, ResponseSuffixTitle, ResponseSuffixMessage);
    internal static readonly DiagnosticDescriptor Colocation = Create(
        HttpDiagnosticIds.Colocation, ColocationTitle, ColocationMessage);
    internal static readonly DiagnosticDescriptor CreatedRoute = Create(
        HttpDiagnosticIds.CreatedRoute, CreatedRouteTitle, CreatedRouteMessage);
    internal static readonly DiagnosticDescriptor MediatorMapping = Create(
        HttpDiagnosticIds.MediatorMapping, MediatorMappingTitle, MediatorMappingMessage);
    internal static readonly DiagnosticDescriptor MetadataFormat = Create(
        HttpDiagnosticIds.MetadataFormat, MetadataFormatTitle, MetadataFormatMessage);
    internal static readonly DiagnosticDescriptor Authorization = Create(
        HttpDiagnosticIds.Authorization, AuthorizationTitle, AuthorizationMessage);
    internal static readonly DiagnosticDescriptor DuplicateAuthorization = Create(
        HttpDiagnosticIds.DuplicateAuthorization, DuplicateAuthorizationTitle, DuplicateAuthorizationMessage);
    internal static readonly DiagnosticDescriptor Pagination = Create(
        HttpDiagnosticIds.Pagination, PaginationTitle, PaginationMessage);
    internal static readonly DiagnosticDescriptor FeatureVisibility = Create(
        HttpDiagnosticIds.FeatureVisibility, FeatureVisibilityTitle, FeatureVisibilityMessage);

    internal static ImmutableArray<DiagnosticDescriptor> Architecture { get; } =
    [
        EndpointLayout,
        RequestSuffix, ResponseSuffix, Colocation, Authorization,
        DuplicateAuthorization, Pagination
    ];

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(id, title, message, HttpConventions.DiagnosticCategory, DiagnosticSeverity.Warning, isEnabledByDefault: true);
    }
}
