using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Metadata;

internal static class HttpStrictMetadata
{
    internal static (string? Value, Location Location)? ConstantString(Compilation compilation, IPropertySymbol? property,
        CancellationToken cancellationToken)
    {
        if (property is not { GetMethod: not null, Parameters.IsEmpty: true })
        {
            return null;
        }

        var definition = property.OriginalDefinition;
        var implementation = definition.PartialImplementationPart ?? definition;
        if (implementation.DeclaringSyntaxReferences.FirstOrDefault() is not { } declaration
            || !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return null;
        }

        var expression = HttpMetadata.SourceExpression(implementation, cancellationToken,
            candidate => HttpMetadataInitializer.IsUnchanged(compilation, candidate.ContainingType, definition, cancellationToken),
            ReturnAfterConstantDeclarations);
        if (expression is null)
        {
            return null;
        }

        var model = compilation.GetSemanticModel(expression.SyntaxTree);
        return !model.GetConversion(expression, cancellationToken).IsUserDefined
            && model.GetConstantValue(expression, cancellationToken) is { HasValue: true, Value: null or string } constant
            ? ((string?)constant.Value, expression.GetLocation()) : null;
    }

    private static ExpressionSyntax? ReturnAfterConstantDeclarations(BlockSyntax body) =>
        body.Statements.LastOrDefault() is ReturnStatementSyntax returned
            && body.Statements.Take(body.Statements.Count - 1).All(statement => statement is LocalDeclarationStatementSyntax { IsConst: true })
            ? returned.Expression : null;
}
