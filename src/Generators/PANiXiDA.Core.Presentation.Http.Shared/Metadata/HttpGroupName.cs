using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Presentation.Http.Shared.Metadata;

internal static class HttpGroupName
{
    internal static bool MatchesFeature(Compilation compilation, IPropertySymbol? property, string feature, CancellationToken cancellationToken)
    {
        var implementation = property?.PartialImplementationPart ?? property;
        if (implementation?.DeclaringSyntaxReferences.FirstOrDefault() is not { } declaration
            || !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return false;
        }

        var expression = HttpMetadata.SourceExpression(implementation, cancellationToken, candidate =>
            HttpMetadataInitializer.IsUnchanged(compilation, candidate.ContainingType, property!, cancellationToken));
        return expression is not null
            && compilation.GetSemanticModel(expression.SyntaxTree).GetConstantValue(expression, cancellationToken) is { Value: string value }
            && string.Equals(value, feature, StringComparison.Ordinal);
    }
}
