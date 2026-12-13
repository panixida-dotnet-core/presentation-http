using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private const string ResponseProperty = "Response";

    private bool? TargetsHandlerResponse(IOperation receiver, ResponseScope scope)
    {
        var (response, declaration) = ResolveResponseArgument(receiver, scope);
        if (response is IParameterReferenceOperation parameter)
        {
            return IsHandlerInput(parameter, httpResponse, declaration) ? true : null;
        }

        if (response is not IPropertyReferenceOperation property || !IsContextResponse(property.Property))
        {
            return null;
        }

        var (context, contextScope) = ResolveResponseArgument(property.Instance!, declaration);
        return context switch
        {
            IObjectCreationOperation creation when HttpSymbols.Same(creation.Type, defaultHttpContext) => false,
            IParameterReferenceOperation input when IsHandlerInput(input, httpContext, contextScope) => true,
            _ => null
        };
    }

    private bool IsHandlerInput(IParameterReferenceOperation reference, ITypeSymbol? type, ResponseScope scope) =>
        HttpSymbols.Same(reference.Parameter.Type, type)
        && HttpSymbols.Same(HttpSymbols.MethodDefinition((IMethodSymbol)reference.Parameter.ContainingSymbol),
            HttpSymbols.MethodDefinition(scope.ResultFrames[0].Method))
        && HttpOperations.IsUnmodified(reference, cancellationToken);

    private bool IsContextResponse(IPropertySymbol property)
    {
        while (property.OverriddenProperty is { } parent)
        {
            property = parent;
        }

        return property.Name == ResponseProperty && HttpSymbols.Same(property.ContainingType, httpContext);
    }
}
