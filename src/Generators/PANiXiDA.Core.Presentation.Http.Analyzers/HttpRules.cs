using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal static class HttpRules
{
    internal const string Category = "PPresentationHttp";

    internal static readonly DiagnosticDescriptor GroupLayout = Create(HttpDiagnosticIds.GroupLayout, "Place the HTTP group at its feature root", "Move '{0}' to {1}/<Feature> and use the namespace that matches its folder");
    internal static readonly DiagnosticDescriptor GroupTypeName = Create(HttpDiagnosticIds.GroupTypeName, "Name the HTTP group after its feature", "Rename HTTP group '{0}' to '{1}'");
    internal static readonly DiagnosticDescriptor GroupName = Create(HttpDiagnosticIds.GroupName, "Use the feature name as HTTP group metadata", "Set '{0}.Name' to '{1}' after checking OpenAPI tags and version metadata");
    internal static readonly DiagnosticDescriptor GroupProperty = Create(HttpDiagnosticIds.GroupProperty, "Expose read-only HTTP group metadata", "Expose '{0}.{1}' with a public getter and remove any set or init accessor");
    internal static readonly DiagnosticDescriptor EndpointLayout = Create(HttpDiagnosticIds.EndpointLayout, "Place the HTTP endpoint under its group", "Place '{0}' in a {1} or {2} scenario under its single IEndpoint<TGroup> feature root and match the namespace to the folder");
    internal static readonly DiagnosticDescriptor EndpointSuffix = Create(HttpDiagnosticIds.EndpointSuffix, "Use the Endpoint suffix", "Rename '{0}' to end with 'Endpoint'");
    internal static readonly DiagnosticDescriptor Sealed = Create(HttpDiagnosticIds.Sealed, "Seal the concrete HTTP type", "Seal concrete HTTP type '{0}'");
    internal static readonly DiagnosticDescriptor MapperSuffix = Create(HttpDiagnosticIds.MapperSuffix, "Use the Mapper suffix", "Rename Mapperly type '{0}' to end with 'Mapper'");
    internal static readonly DiagnosticDescriptor RequestSuffix = Create(HttpDiagnosticIds.RequestSuffix, "Use the Request suffix", "Rename HTTP input '{0}' to end with 'Request' and account for its OpenAPI schema name");
    internal static readonly DiagnosticDescriptor ResponseSuffix = Create(HttpDiagnosticIds.ResponseSuffix, "Use the Response suffix", "Rename HTTP output '{0}' to end with 'Response' and account for its OpenAPI schema name");
    internal static readonly DiagnosticDescriptor Colocation = Create(HttpDiagnosticIds.Colocation, "Keep HTTP scenario components together", "Move '{0}' to the folder and namespace of '{1}'");
    internal static readonly DiagnosticDescriptor CreatedRoute = Create(HttpDiagnosticIds.CreatedRoute, "Use a typed endpoint name for CreatedAtRoute", "Pass routeName as new <Target>Endpoint().Name for the registered destination");
    internal static readonly DiagnosticDescriptor MediatorMapping = Create(HttpDiagnosticIds.MediatorMapping, "Map mediator messages in their HTTP scenario", "Pass the message to '{0}' directly from a mapper in the endpoint's scenario");
    internal static readonly DiagnosticDescriptor MetadataFormat = Create(HttpDiagnosticIds.MetadataFormat, "Use the HTTP metadata format", "Write '{0}.{1}' as {2} and account for the published HTTP contract");
    internal static readonly DiagnosticDescriptor Authorization = Create(HttpDiagnosticIds.Authorization, "Declare authorization for the HTTP registration", "Declare RequireAuthorization or AllowAnonymous on this registration or its group");
    internal static readonly DiagnosticDescriptor DuplicateAuthorization = Create(HttpDiagnosticIds.DuplicateAuthorization, "Reuse the HTTP authorization declaration", "Remove the redundant '{0}' declaration after checking the effective policy");
    internal static readonly DiagnosticDescriptor Pagination = Create(HttpDiagnosticIds.Pagination, "Match HTTP pagination input, metadata and body", "Align {0} on this registration: PaginationParameters, paginated Produces (HTTP 200), and the matching paginated TypedResults.Ok response must agree");

    internal static ImmutableArray<DiagnosticDescriptor> All { get; } =
    [
        GroupLayout, GroupTypeName, GroupName, GroupProperty, EndpointLayout, EndpointSuffix, Sealed, MapperSuffix,
        RequestSuffix, ResponseSuffix, Colocation, CreatedRoute, MediatorMapping, MetadataFormat, Authorization,
        DuplicateAuthorization, Pagination
    ];

    private static DiagnosticDescriptor Create(string id, string title, string message)
    {
        return new DiagnosticDescriptor(id, title, message, Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);
    }
}
