using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private const string EndpointNameArgument = "endpointName";
    private const string MetadataItemsArgument = "items";

    private static bool TryGetRegistrationName(HttpRegistrations registrations, HttpRegistrations.Registration registration,
        HttpSymbols symbols, (string? Value, Location Location)? defaultName, out string? registeredName)
    {
        var names = new List<IOperation>();
        foreach (var convention in registration.Conventions)
        {
            if (registrations.IsMetadata(convention, HttpMemberNames.WithName))
            {
                names.Add(HttpOperations.Argument(convention, EndpointNameArgument)!.Value);
            }

            if (registrations.IsMetadata(convention, HttpMemberNames.WithMetadata))
            {
                var values = NameMetadataValues(convention, symbols, includeEndpointNames: false);
                if (values is null)
                {
                    registeredName = null;
                    return false;
                }

                names.AddRange(values);
            }
        }

        if (names.Count == 0)
        {
            registeredName = defaultName?.Value;
            return defaultName.HasValue;
        }

        if (names.Count == 1 && names[0].ConstantValue is { HasValue: true } constant)
        {
            registeredName = constant.Value as string;
            return true;
        }

        registeredName = null;
        return false;
    }

    private static IOperation[]? NameMetadataValues(IInvocationOperation call, HttpSymbols symbols, bool includeEndpointNames)
    {
        var argument = HttpOperations.Argument(call, MetadataItemsArgument)!.Value;
        var items = HttpOperations.Unwrap(argument) switch
        {
            IArrayCreationOperation { Initializer: { } array } => array.ElementValues,
            ICollectionExpressionOperation collection => collection.Elements,
            _ => default
        };
        if (items.IsDefault)
        {
            return null;
        }

        var names = new List<IOperation>();
        foreach (var item in items)
        {
            var metadata = HttpOperations.Unwrap(item)!;
            if (metadata.ConstantValue.HasValue)
            {
                continue;
            }

            if (metadata is not IObjectCreationOperation creation)
            {
                return null;
            }

            var isEndpointName = HttpSymbols.Same(creation.Type, symbols.EndpointNameMetadata);
            if (!isEndpointName && !HttpSymbols.Same(creation.Type, symbols.RouteNameMetadata))
            {
                return null;
            }

            if (!isEndpointName || includeEndpointNames)
            {
                names.Add(creation.Arguments.Single().Value);
            }
        }

        return [.. names];
    }
}
