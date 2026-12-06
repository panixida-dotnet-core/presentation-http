using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal sealed partial class HttpRegistrations
{
    internal bool IsAuthorization(IInvocationOperation call)
    {
        return call.TargetMethod.Name is "AllowAnonymous" or "RequireAuthorization"
            && HttpOperations.IsDeclaredBy(call, symbols.AuthorizationExtensions);
    }

    internal bool IsMetadata(IInvocationOperation call, string name)
    {
        return call.TargetMethod.Name == name
            && (HttpOperations.IsDeclaredBy(call, symbols.OpenApiExtensions)
                || HttpOperations.IsDeclaredBy(call, symbols.ConventionExtensions)
                || HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions));
    }

    private bool IsRegistration(IInvocationOperation call)
    {
        return call.TargetMethod.Name is "Map" or "MapGet" or "MapPost" or "MapPut" or "MapDelete" or "MapPatch" or "MapMethods" or "MapFallback"
            && (HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions)
                || call.TargetMethod.Name == "MapFallback" && HttpOperations.IsDeclaredBy(call, symbols.FallbackExtensions))
            && (HttpSymbols.Same(HttpOperations.Unwrap(HttpOperations.Receiver(call))?.Type, symbols.MapBuilder)
                || HttpSymbols.Same(BuilderOrigin(HttpOperations.Receiver(call))?.Type, symbols.MapBuilder));
    }

    private bool IsBuilderGroup(IPropertyReferenceOperation property)
    {
        return property.Property.Name == "Group" && HttpSymbols.Same(property.Property.ContainingType, symbols.MapBuilder);
    }

    private IOperation? BuilderOrigin(IOperation? receiver)
    {
        if (MappedGroups(receiver).LastOrDefault() is { } group)
        {
            receiver = HttpOperations.Receiver(group);
        }

        var origin = Origin(receiver);
        return origin is IPropertyReferenceOperation property && IsBuilderGroup(property)
            ? Origin(property.Instance)
            : origin;
    }

    private bool IsMapGroup(IInvocationOperation call)
    {
        return call.TargetMethod.Name == "MapGroup" && HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions);
    }

    private bool AppliesTo(IInvocationOperation convention, IInvocationOperation registration)
    {
        return RunsWith(convention.Syntax, registration.Syntax)
            && HttpOperations.SameSyntax(Origin(HttpOperations.Receiver(convention)), registration);
    }

    private IOperation? Origin(IOperation? value)
    {
        while (true)
        {
            value = HttpOperations.Unwrap(value);
            switch (value)
            {
                case ILocalReferenceOperation local:
                    var initializer = HttpOperations.LocalValue(local, cancellationToken);
                    if (initializer is null)
                    {
                        return value;
                    }

                    value = initializer;
                    break;
                case IInvocationOperation invocation when
                    HttpOperations.IsDeclaredBy(invocation, symbols.MapBuilder) && invocation.TargetMethod.Name == "ApplyMetadata":
                    value = HttpOperations.Argument(invocation, "builder")?.Value;
                    break;
                case IInvocationOperation invocation when IsFluentConvention(invocation):
                    value = HttpOperations.Receiver(invocation);
                    break;
                default:
                    return value;
            }
        }
    }

    private bool IsFluentConvention(IInvocationOperation invocation)
    {
        return IsAuthorization(invocation) || HttpOperations.IsDeclaredBy(invocation, symbols.ConventionExtensions)
            || HttpOperations.IsDeclaredBy(invocation, symbols.OpenApiExtensions)
            || HttpOperations.IsDeclaredBy(invocation, symbols.VersioningExtensions)
            || symbols.MiddlewareConventionExtensions.Any(type => HttpOperations.IsDeclaredBy(invocation, type))
            || HttpOperations.IsDeclaredBy(invocation, symbols.EndpointFilters) && invocation.TargetMethod.Name is "AddEndpointFilter" or "AddEndpointFilterFactory"
            || HttpOperations.IsDeclaredBy(invocation, symbols.RouteExtensions) && invocation.TargetMethod.Name is "Accepts" or "Produces";
    }
}
