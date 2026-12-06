using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal sealed partial class HttpRegistrations
{
    private const string MapGet = "MapGet";
    private const string MapPost = "MapPost";
    private const string MapPut = "MapPut";
    private const string MapDelete = "MapDelete";
    private const string MapPatch = "MapPatch";
    private const string MapMethods = "MapMethods";
    private const string MapFallback = "MapFallback";
    private const string MapGroup = "MapGroup";
    private const string GroupProperty = "Group";
    private const string ApplyMetadata = "ApplyMetadata";
    private const string BuilderArgument = "builder";
    private const string AddEndpointFilter = "AddEndpointFilter";
    private const string AddEndpointFilterFactory = "AddEndpointFilterFactory";

    private static readonly HashSet<string> s_registrationNames = new(StringComparer.Ordinal)
    {
        HttpMemberNames.Map, MapGet, MapPost, MapPut, MapDelete, MapPatch, MapMethods, MapFallback
    };

    internal bool IsAuthorization(IInvocationOperation call)
    {
        return call.TargetMethod.Name is HttpMemberNames.AllowAnonymous or HttpMemberNames.RequireAuthorization
            && HttpOperations.IsDeclaredBy(call, symbols.AuthorizationExtensions);
    }

    internal bool IsMetadata(IInvocationOperation call, string name)
    {
        return call.TargetMethod.Name == name
            && (HttpOperations.IsDeclaredBy(call, symbols.OpenApiExtensions)
                || HttpOperations.IsDeclaredBy(call, symbols.ConventionExtensions)
                || HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions));
    }

    internal bool IsKnownBuilderCall(IInvocationOperation call)
    {
        return HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions)
            || HttpOperations.IsDeclaredBy(call, symbols.FallbackExtensions)
            || HttpOperations.IsDeclaredBy(call, symbols.EndpointMapper)
            || HttpOperations.IsDeclaredBy(call, symbols.MapBuilder)
            || IsFluentConvention(call);
    }

    private bool IsRegistration(IInvocationOperation call)
    {
        return s_registrationNames.Contains(call.TargetMethod.Name)
            && (HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions)
                || call.TargetMethod.Name == MapFallback && HttpOperations.IsDeclaredBy(call, symbols.FallbackExtensions))
            && (HttpSymbols.Same(HttpOperations.Unwrap(HttpOperations.Receiver(call))?.Type, symbols.MapBuilder)
                || HttpSymbols.Same(BuilderOrigin(HttpOperations.Receiver(call))?.Type, symbols.MapBuilder));
    }

    private bool IsBuilderGroup(IPropertyReferenceOperation property)
    {
        return property.Property.Name == GroupProperty && HttpSymbols.Same(property.Property.ContainingType, symbols.MapBuilder);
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
        return call.TargetMethod.Name == MapGroup && HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions);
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
                    HttpOperations.IsDeclaredBy(invocation, symbols.MapBuilder) && invocation.TargetMethod.Name == ApplyMetadata:
                    value = HttpOperations.Argument(invocation, BuilderArgument)?.Value;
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
            || HttpOperations.IsDeclaredBy(invocation, symbols.EndpointFilters) && invocation.TargetMethod.Name is AddEndpointFilter or AddEndpointFilterFactory
            || HttpOperations.IsDeclaredBy(invocation, symbols.RouteExtensions) && invocation.TargetMethod.Name is HttpMemberNames.Accepts or HttpMemberNames.Produces;
    }
}
