using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private const string CompletionSourceType = "System.Threading.Tasks.TaskCompletionSource";
    private const string GenericCompletionSourceType = CompletionSourceType + "`1";
    private const string CompletionSourceTask = nameof(TaskCompletionSource<>.Task);
    private const string CompleteTask = nameof(TaskCompletionSource<>.SetResult);

    private bool AwaitsReleaseAfter(SyntaxNode expression, SyntaxNode declaration, ResponseScope scope, SemanticModel callerModel,
        SyntaxNode caller, IEnumerable<SyntaxNode> resets)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return ResponseNodes(declaration).OfType<AwaitExpressionSyntax>().Any(wait =>
            wait.Parent is ExpressionStatementSyntax { Parent: BlockSyntax block } statement
            && block.Span.Contains(expression.Span) && statement.Span.End <= expression.SpanStart
            && model.GetOperation(wait.Expression, cancellationToken) is { } awaited
            && IsReleasedAfter(ResponseArgumentOrigin(awaited, scope), callerModel, caller, resets));
    }

    private bool IsReleasedAfter(IOperation awaited, SemanticModel model, SyntaxNode caller, IEnumerable<SyntaxNode> resets)
    {
        if (awaited is not IPropertyReferenceOperation { Property.Name: CompletionSourceTask, Instance: ILocalReferenceOperation source } taskProperty
            || !IsTaskCompletionSource(taskProperty.Property.ContainingType)
            || HttpOperations.LocalValue(source, cancellationToken) is not IObjectCreationOperation
            {
                Syntax.Parent.Parent.Parent.Parent: LocalDeclarationStatementSyntax { Parent: BlockSyntax block }
            })
        {
            return false;
        }

        var release = TaskRelease(source, model, caller);
        return release?.Parent is ExpressionStatementSyntax statement && statement.Parent == block
            && resets.All(reset => reset.Span.End < release.SpanStart);
    }

    private SyntaxNode? TaskRelease(ILocalReferenceOperation source, SemanticModel model, SyntaxNode caller)
    {
        var uses = caller.DescendantNodes().OfType<IdentifierNameSyntax>().Where(identifier => identifier.Identifier.ValueText == source.Local.Name)
            .Select(identifier => model.GetOperation(identifier, cancellationToken)).OfType<ILocalReferenceOperation>()
            .Where(reference => HttpSymbols.Same(reference.Local, source.Local)).Select(reference => reference.Parent);
        SyntaxNode? release = null;
        foreach (var use in uses)
        {
            if (use is IPropertyReferenceOperation { Property.Name: CompletionSourceTask })
            {
                continue;
            }

            if (release is not null || use is not IInvocationOperation invocation || invocation.TargetMethod.Name != CompleteTask)
            {
                return null;
            }

            release = invocation.Syntax;
        }

        return release;
    }

    private bool IsTaskCompletionSource(INamedTypeSymbol type) => HttpSymbols.Same(type,
        symbols.Compilation.GetTypeByMetadataName(CompletionSourceType))
        || HttpSymbols.Same(type.OriginalDefinition, symbols.Compilation.GetTypeByMetadataName(GenericCompletionSourceType));
}
