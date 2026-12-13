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
        if (operand is IInvocationOperation configure && configure.TargetMethod.Name == nameof(Task.ConfigureAwait)
            && IsFrameworkAwaitable(configure.TargetMethod.ContainingType, compilation))
        {
            return ResolveLocalValue(configure.Instance, cancellationToken);
        }

        return operand;
    }

    internal static bool IsFrameworkAwaitable(INamedTypeSymbol type, Compilation compilation) => s_awaitableTypes.Any(name =>
        HttpSymbols.Same(compilation.GetTypeByMetadataName(name), type.OriginalDefinition));

    internal static bool IsTaskWhenAll(IInvocationOperation call, Compilation compilation) => call.TargetMethod.Name == nameof(Task.WhenAll)
        && IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task));

    internal static ImmutableArray<IOperation> AggregateTaskValues(IOperation? argument) => argument switch
    {
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
        ICollectionExpressionOperation collection => collection.Elements,
        IConversionOperation { OperatorMethod: null } conversion => AggregateTaskValues(conversion.Operand),
        _ => []
    };
}
