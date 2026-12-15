using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static bool CollectionUsesAreKnown(SyntaxNode declaration, SemanticModel model, ISymbol symbol,
        Func<IOperation, bool> isKnown, CancellationToken cancellationToken) => declaration.DescendantNodes().OfType<IdentifierNameSyntax>()
        .Where(identifier => identifier.Identifier.ValueText == symbol.Name)
        .Select(identifier => model.GetOperation(CollectionReferenceExpression(identifier), cancellationToken)).OfType<IOperation>()
        .Where(reference => HttpSymbols.Same(CollectionReference(reference), symbol))
        .All(isKnown);

    private static ExpressionSyntax CollectionReferenceExpression(IdentifierNameSyntax identifier) => identifier.Parent switch
    {
        MemberAccessExpressionSyntax member when member.Name == identifier => member,
        MemberBindingExpressionSyntax binding => binding,
        _ => identifier
    };

    private static ISymbol? CollectionReference(IOperation reference) => reference switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        IFieldReferenceOperation field => field.Field.OriginalDefinition,
        _ => null
    };
}
