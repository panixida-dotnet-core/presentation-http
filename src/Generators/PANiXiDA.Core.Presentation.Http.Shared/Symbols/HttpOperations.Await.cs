using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static readonly string[] s_awaitableTypes =
        [HttpMetadataNames.Task, HttpMetadataNames.TaskOfValue, HttpMetadataNames.ValueTask, HttpMetadataNames.ValueTaskOfValue];

    internal static IEnumerable<SyntaxNode> ExecutableNodes(SyntaxNode declaration) => declaration
        .DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));

    internal static bool IsSuspension(SyntaxNode node) => node.ChildTokens().Any(token => token.IsKind(SyntaxKind.AwaitKeyword));

    internal static IOperation? AwaitedValue(IOperation? operation, Compilation compilation, CancellationToken cancellationToken)
    {
        var operand = ResolveLocalValue(operation, cancellationToken);
        if (operand is IInvocationOperation configure && IsFrameworkConfigureAwait(configure, compilation))
        {
            return ResolveLocalValue(configure.Instance, cancellationToken);
        }

        return operand;
    }

    internal static bool IsFrameworkAwaitable(INamedTypeSymbol type, Compilation compilation) => s_awaitableTypes.Any(name =>
        HttpSymbols.Same(compilation.GetTypeByMetadataName(name), type.OriginalDefinition));

    private static bool IsFrameworkConfigureAwait(IInvocationOperation call, Compilation compilation) =>
        call.TargetMethod.Name == nameof(Task.ConfigureAwait) && IsFrameworkAwaitable(call.TargetMethod.ContainingType, compilation);

    internal static bool IsTaskAggregate(IInvocationOperation call, Compilation compilation) => call.TargetMethod.Name == nameof(Task.WhenAll)
        ? IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task)) : IsBlockingTaskJoin(call, compilation);

    internal static ImmutableArray<IOperation> AggregateTaskValues(IOperation? argument, CancellationToken cancellationToken) => argument switch
    {
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
        ICollectionExpressionOperation collection => collection.Elements,
        IConversionOperation { OperatorMethod: null } conversion => AggregateTaskValues(conversion.Operand, cancellationToken),
        ILocalReferenceOperation { Local.Type: IArrayTypeSymbol } local => AggregateTaskValues(StableTaskCollection(local, cancellationToken), cancellationToken),
        _ => []
    };

    private static IOperation? StableTaskCollection(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration || declaration.Variable.Initializer is not { Value: var initializer })
        {
            return null;
        }

        var references = declaration.Block.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(identifier => identifier.Identifier.ValueText == local.Local.Name)
            .Select(identifier => declaration.Model.GetOperation(identifier, cancellationToken)).OfType<ILocalReferenceOperation>()
            .Where(reference => HttpSymbols.Same(reference.Local, local.Local));

        return references.All(reference => IsTaskJoinArgument(reference, declaration.Model.Compilation))
            ? declaration.Model.GetOperation(initializer, cancellationToken) : null;
    }

    private static bool IsTaskJoinArgument(ILocalReferenceOperation reference, Compilation compilation)
    {
        var parent = reference.Parent;
        while (parent is IConversionOperation { OperatorMethod: null } conversion)
        {
            parent = conversion.Parent;
        }

        return parent is IArgumentOperation { Parent: IInvocationOperation call } && IsTaskAggregate(call, compilation);
    }
}
