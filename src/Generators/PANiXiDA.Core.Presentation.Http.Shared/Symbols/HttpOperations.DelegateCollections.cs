using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static (IOperation Operation, TScope Scope)[]? DelegateCollectionElements<TScope>(
        (IOperation Operation, TScope Scope) collection, Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve,
        CancellationToken cancellationToken) => collection.Operation switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => [.. initializer.ElementValues.Select(element => (element, collection.Scope))],
            ICollectionExpressionOperation expression => [.. expression.Elements.SelectMany(element =>
                ExpandDelegateElement(element, collection.Scope, resolve, cancellationToken))],
            IConversionOperation { OperatorMethod: null } conversion =>
                DelegateCollectionElements((conversion.Operand, collection.Scope), resolve, cancellationToken),
            { ConstantValue: { HasValue: true, Value: null } } => [],
            _ => null
        };

    private static (IOperation Operation, TScope Scope)[] ExpandDelegateElement<TScope>(IOperation element, TScope scope,
        Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve, CancellationToken cancellationToken)
    {
        if (element is not ISpreadOperation spread)
        {
            return [(element, scope)];
        }

        var collection = Unwrap(spread.Operand);
        var value = collection is ILocalReferenceOperation local && HasOnlySpreadReferences(local, cancellationToken)
            ? resolve(local, scope) : (spread.Operand, scope);
        return DelegateCollectionElements(value, resolve, cancellationToken) ?? [(element, scope)];
    }

    private static bool HasOnlySpreadReferences(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration)
        {
            return false;
        }

        return declaration.Block.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(identifier => identifier.Identifier.ValueText == local.Local.Name)
            .Select(identifier => declaration.Model.GetOperation(identifier, cancellationToken)).OfType<ILocalReferenceOperation>()
            .Where(reference => HttpSymbols.Same(reference.Local, local.Local))
            .All(reference => reference.Parent is ISpreadOperation);
    }
}
