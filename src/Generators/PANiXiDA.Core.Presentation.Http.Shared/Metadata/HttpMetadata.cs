using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal static class HttpMetadata
{
    internal static bool TryGetString(Compilation compilation, IPropertySymbol? property, CancellationToken cancellationToken,
        out string? value, out Location? location)
    {
        value = null;
        location = null;
        var expression = SourceExpression(property, cancellationToken);
        if (expression is null)
        {
            return false;
        }

        var constant = compilation.GetSemanticModel(expression.SyntaxTree).GetConstantValue(expression, cancellationToken);
        if (!constant.HasValue || constant.Value is not (null or string))
        {
            return false;
        }

        value = (string?)constant.Value;
        location = expression.GetLocation();
        return true;
    }

    internal static ExpressionSyntax? SourceExpression(IPropertySymbol? property, CancellationToken cancellationToken)
    {
        if (property?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is not PropertyDeclarationSyntax syntax)
        {
            return null;
        }

        var getter = syntax.AccessorList?.Accessors.FirstOrDefault(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration));
        var expression = syntax.ExpressionBody?.Expression ?? getter?.ExpressionBody?.Expression
            ?? (getter?.Body is { Statements.Count: 1 } block && block.Statements[0] is ReturnStatementSyntax statement ? statement.Expression : null);

        if (expression is null && property.SetMethod is null && getter is { Body: null, ExpressionBody: null }
            && property.ContainingType.InstanceConstructors.All(constructor => constructor.IsImplicitlyDeclared))
        {
            expression = syntax.Initializer?.Value;
        }

        return expression;
    }
}
