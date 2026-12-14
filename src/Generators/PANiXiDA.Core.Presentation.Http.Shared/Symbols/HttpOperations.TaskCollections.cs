using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static ImmutableArray<IOperation> AggregateTaskValues(IOperation? argument, CancellationToken cancellationToken)
        => [.. AggregateTaskValues(argument, false, static (_, _) => null, cancellationToken).Select(value => value.Operation)];

    internal static ImmutableArray<(IOperation Operation, TScope Scope)> AggregateTaskValues<TScope>(IOperation? argument, TScope scope,
        Func<IParameterReferenceOperation, TScope, (IOperation Operation, TScope Scope)?> parameterSource, CancellationToken cancellationToken)
    {
        var values = KnownAggregateTaskValues(argument, scope, parameterSource, cancellationToken);
        return values.IsDefault ? [] : values;
    }

    private static ImmutableArray<(IOperation Operation, TScope Scope)> KnownAggregateTaskValues<TScope>(IOperation? argument, TScope scope,
        Func<IParameterReferenceOperation, TScope, (IOperation Operation, TScope Scope)?> parameterSource, CancellationToken cancellationToken) => argument switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => [.. initializer.ElementValues.Select(value => (value, scope))],
            IArrayCreationOperation array when array.DimensionSizes.Any(size => size.ConstantValue.Value is 0) => [],
            ICollectionExpressionOperation collection => [.. collection.Elements.SelectMany(element => ExpandTaskSpread(element, scope, parameterSource, cancellationToken))],
            IConversionOperation { OperatorMethod: null } conversion => KnownAggregateTaskValues(conversion.Operand, scope, parameterSource, cancellationToken),
            ILocalReferenceOperation { Local.Type: IArrayTypeSymbol } local =>
                KnownAggregateTaskValues(StableTaskCollection(local, cancellationToken), scope, parameterSource, cancellationToken),
            IParameterReferenceOperation parameter when parameterSource(parameter, scope) is { } source
                && !SameSyntax(source.Operation, parameter) && IsStableTaskCollectionParameter(parameter, cancellationToken) =>
                KnownAggregateTaskValues(source.Operation, source.Scope, parameterSource, cancellationToken),
            _ => default
        };

    private static ImmutableArray<(IOperation Operation, TScope Scope)> ExpandTaskSpread<TScope>(IOperation element, TScope scope,
        Func<IParameterReferenceOperation, TScope, (IOperation Operation, TScope Scope)?> parameterSource, CancellationToken cancellationToken)
    {
        if (element is not ISpreadOperation spread)
        {
            return [(element, scope)];
        }

        if (spread.ElementConversion.MethodSymbol is not null)
        {
            return [(spread, scope)];
        }

        var values = KnownAggregateTaskValues(spread.Operand, scope, parameterSource, cancellationToken);
        return values.IsDefault ? [(spread, scope)] : values;
    }

    private static IOperation? StableTaskCollection(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration || declaration.Variable.Initializer is not { Value: var initializer })
        {
            return null;
        }

        return OnlyReadsTaskCollection(declaration.Block, declaration.Model, local.Local, local, cancellationToken)
            ? declaration.Model.GetOperation(initializer, cancellationToken) : null;
    }

    private static bool IsStableTaskCollectionParameter(IParameterReferenceOperation reference, CancellationToken cancellationToken)
    {
        var model = reference.SemanticModel!;
        return OnlyReadsTaskCollection(model.SyntaxTree.GetRoot(cancellationToken), model, reference.Parameter, reference, cancellationToken);
    }

    private static bool OnlyReadsTaskCollection(SyntaxNode declaration, SemanticModel model, ISymbol symbol, IOperation consumed,
        CancellationToken cancellationToken) => declaration.DescendantNodes().OfType<IdentifierNameSyntax>()
        .Where(identifier => identifier.Identifier.ValueText == symbol.Name)
        .Select(identifier => model.GetOperation(identifier, cancellationToken)).OfType<IOperation>()
        .Where(reference => HttpSymbols.Same(TaskCollectionReference(reference), symbol))
        .All(reference => SameSyntax(reference, consumed) || IsTaskJoinArgument(reference, model.Compilation));

    private static ISymbol? TaskCollectionReference(IOperation reference) => reference switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        _ => null
    };

    private static bool IsTaskJoinArgument(IOperation reference, Compilation compilation)
    {
        var parent = reference.Parent;
        while (parent is IConversionOperation { OperatorMethod: null } or ISpreadOperation or ICollectionExpressionOperation)
        {
            parent = parent.Parent;
        }

        return parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation call } && IsTaskAggregate(call, compilation);
    }
}
