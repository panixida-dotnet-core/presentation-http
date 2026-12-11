using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Metadata;

internal static class HttpMetadata
{
    internal static (string? Value, Location Location)? ConstantString(Compilation compilation, IPropertySymbol? property,
        CancellationToken cancellationToken)
    {
        var expression = SourceExpression(property, cancellationToken);
        if (expression is null)
        {
            return null;
        }

        var constant = compilation.GetSemanticModel(expression.SyntaxTree).GetConstantValue(expression, cancellationToken);
        return constant is { HasValue: true, Value: null or string }
            ? ((string?)constant.Value, expression.GetLocation())
            : null;
    }

    internal static ExpressionSyntax? SourceExpression(IPropertySymbol? property, CancellationToken cancellationToken,
        Func<IPropertySymbol, bool>? hasReadOnlyInitializer = null, Func<BlockSyntax, ExpressionSyntax?>? blockExpression = null)
    {
        if (property?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellationToken) is not PropertyDeclarationSyntax syntax)
        {
            return null;
        }

        if (syntax.ExpressionBody is { } expression)
        {
            return expression.Expression;
        }

        var getter = syntax.AccessorList!.Accessors.FirstOrDefault(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration));
        return getter switch
        {
            { ExpressionBody: { } body } => body.Expression,
            { Body: { } block } => block.Statements.Count == 1 && block.Statements[0] is ReturnStatementSyntax statement
                ? statement.Expression : blockExpression?.Invoke(block),
            { Body: null } when property.SetMethod is null
                && (hasReadOnlyInitializer?.Invoke(property)
                    ?? property.ContainingType.InstanceConstructors.All(constructor => constructor.IsImplicitlyDeclared)) =>
                syntax.Initializer?.Value,
            _ => null
        };
    }
}
