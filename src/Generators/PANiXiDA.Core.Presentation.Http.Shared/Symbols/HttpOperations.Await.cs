using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private const string ContinueOnCapturedContextOption = "ContinueOnCapturedContext";
    private const string SuppressThrowingOption = "SuppressThrowing";
    private const string ForceYieldingOption = "ForceYielding";

    private static readonly string[] s_awaitableTypes =
        [HttpMetadataNames.Task, HttpMetadataNames.TaskOfValue, HttpMetadataNames.ValueTask, HttpMetadataNames.ValueTaskOfValue];

    internal static IEnumerable<SyntaxNode> ExecutableNodes(SyntaxNode declaration) => declaration
        .DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));

    internal static bool IsSuspension(SyntaxNode node) => node.ChildTokens().Any(token => token.IsKind(SyntaxKind.AwaitKeyword));

    internal static bool CanSuspend(SyntaxNode node, SemanticModel model, Func<IOperation, IOperation> resolve, CancellationToken cancellationToken)
    {
        if (!IsSuspension(node))
        {
            return false;
        }

        if (node is not AwaitExpressionSyntax wait)
        {
            return true;
        }

        var operand = AwaitedValue(model.GetOperation(wait.Expression, cancellationToken), model.Compilation, cancellationToken,
            requireSynchronousContinuation: true);
        return operand is null || !IsCompletedFrameworkTask(resolve(operand), model.Compilation);
    }

    internal static IOperation? AwaitedValue(IOperation? operation, Compilation compilation, CancellationToken cancellationToken,
        bool requireSynchronousContinuation = false)
    {
        var operand = ResolveLocalValue(operation, cancellationToken);
        if (operand is IInvocationOperation configure
            && HasCompatibleAwaitConfiguration(configure, compilation, cancellationToken, requireSynchronousContinuation))
        {
            return ResolveLocalValue(configure.Instance, cancellationToken);
        }

        return operand;
    }

    internal static bool IsFrameworkAwaitable(INamedTypeSymbol type, Compilation compilation) => s_awaitableTypes.Any(name =>
        HttpSymbols.Same(compilation.GetTypeByMetadataName(name), type.OriginalDefinition));

    private static bool IsCompletedFrameworkTask(IOperation operation, Compilation compilation) => operation switch
    {
        IPropertyReferenceOperation { Property: { IsStatic: true, Name: nameof(Task.CompletedTask) } property } =>
            IsFrameworkAwaitable(property.ContainingType, compilation),
        IInvocationOperation { TargetMethod: { IsStatic: true, Name: nameof(Task.FromResult) } method } =>
            IsFrameworkAwaitable(method.ContainingType, compilation),
        _ => false
    };

    private static bool HasCompatibleAwaitConfiguration(IInvocationOperation configure, Compilation compilation, CancellationToken cancellationToken,
        bool requireSynchronousContinuation = false)
    {
        if (configure.TargetMethod.Name != nameof(Task.ConfigureAwait) || !IsFrameworkAwaitable(configure.TargetMethod.ContainingType, compilation))
        {
            return false;
        }

        var optionType = configure.TargetMethod.Parameters[0].Type;
        if (optionType.SpecialType == SpecialType.System_Boolean)
        {
            return true;
        }

        var argument = configure.Arguments[0].Value;
        var value = ResolveLocalValue(argument, cancellationToken) ?? argument;
        var allowed = TaskOptionValue(optionType, ContinueOnCapturedContextOption)
            | TaskOptionValue(optionType, requireSynchronousContinuation ? SuppressThrowingOption : ForceYieldingOption);
        return value.ConstantValue.Value is int options && (options & ~allowed) == 0;
    }

    private static int TaskOptionValue(ITypeSymbol type, string option) =>
        type.GetMembers(option).OfType<IFieldSymbol>().Select(field => field.ConstantValue).OfType<int>().FirstOrDefault();

    internal static bool IsTaskAggregate(IInvocationOperation call, Compilation compilation) => call.TargetMethod.Name == nameof(Task.WhenAll)
        ? IsDeclaredBy(call, compilation.GetTypeByMetadataName(HttpMetadataNames.Task))
        : call.TargetMethod.Name == nameof(Task.WaitAll) && IsFrameworkTaskWait(call, compilation);

    internal static IOperation AggregateTaskArgument(IInvocationOperation aggregate) =>
        aggregate.Arguments.First(argument => argument.Parameter!.Ordinal == 0).Value;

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

        return parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation call } && IsTaskAggregate(call, compilation);
    }
}
