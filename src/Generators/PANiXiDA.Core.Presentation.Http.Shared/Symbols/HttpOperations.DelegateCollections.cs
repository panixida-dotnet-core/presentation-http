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

        var value = DelegateCollectionSource(spread.Operand, scope, resolve, cancellationToken);
        return DelegateCollectionElements(value, resolve, cancellationToken) ?? [(element, scope)];
    }

    private static (IOperation Operation, TScope Scope) DelegateCollectionSource<TScope>(IOperation argument, TScope scope,
        Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve, CancellationToken cancellationToken)
    {
        var operand = argument;
        while (operand is IConversionOperation { OperatorMethod: null } conversion)
        {
            operand = conversion.Operand;
        }

        return operand switch
        {
            IParameterReferenceOperation => (argument, scope),
            ILocalReferenceOperation local when !HasOnlyDelegateCollectionReads(local, cancellationToken) => (argument, scope),
            _ => resolve(argument, scope)
        };
    }

    private static bool HasOnlyDelegateCollectionReads(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration)
        {
            return false;
        }

        return declaration.Scope.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(identifier => identifier.Identifier.ValueText == local.Local.Name)
            .Select(identifier => declaration.Model.GetOperation(identifier, cancellationToken)).OfType<ILocalReferenceOperation>()
            .Where(reference => HttpSymbols.Same(reference.Local, local.Local))
            .All(IsDelegateCollectionRead);
    }

    private static bool IsDelegateCollectionRead(IOperation reference)
    {
        var parent = reference.Parent;
        while (parent is IConversionOperation { OperatorMethod: null } conversion)
        {
            parent = conversion.Parent;
        }

        return parent is ISpreadOperation or IArgumentOperation
        {
            Parent: IInvocationOperation
            {
                TargetMethod: { Name: nameof(Delegate.Combine), ContainingType.SpecialType: SpecialType.System_Delegate }
            }
        };
    }
}
