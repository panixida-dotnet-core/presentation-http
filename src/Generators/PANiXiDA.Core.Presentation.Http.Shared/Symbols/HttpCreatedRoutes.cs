using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static class HttpCreatedRoutes
{
    private const string ResultsAssembly = "Microsoft.AspNetCore.Http.Results";

    internal static IArgumentOperation? RouteNameArgument(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        var factory = method.ContainingType;
        var assembly = factory.ContainingAssembly;
        return method.Name == HttpMemberNames.CreatedAtRoute
            && (HttpSymbols.Same(factory, assembly.GetTypeByMetadataName(HttpMetadataNames.TypedResults))
                || HttpSymbols.Same(factory, assembly.GetTypeByMetadataName(HttpMetadataNames.Results)))
            && assembly.Name == ResultsAssembly
            ? HttpOperations.Argument(call, HttpMemberNames.RouteNameParameter)
            : null;
    }

    internal static bool IsNamed(IArgumentOperation argument) =>
        !argument.IsImplicit
        && argument.Syntax is ArgumentSyntax { NameColon.Name.Identifier.ValueText: HttpMemberNames.RouteNameParameter };

    internal static bool IsEndpointName(IOperation value, INamedTypeSymbol? endpointContract)
    {
        if (HttpOperations.Unwrap(value) is not IPropertyReferenceOperation property
            || HttpOperations.Unwrap(property.Instance) is not IObjectCreationOperation { Type: INamedTypeSymbol target }
            || !HttpSymbols.IsConcrete(target) || !target.Name.EndsWith(HttpConventions.EndpointSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        var contractProperty = HttpSymbols.ContractProperty(target, endpointContract, HttpMemberNames.Name);
        for (var candidate = property.Property; candidate is not null; candidate = candidate.OverriddenProperty)
        {
            if (HttpSymbols.Same(candidate, contractProperty))
            {
                return true;
            }
        }

        return false;
    }
}
