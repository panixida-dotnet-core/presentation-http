using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private static readonly string[] s_awaitableTypes =
        [HttpMetadataNames.Task, HttpMetadataNames.TaskOfValue, HttpMetadataNames.ValueTask, HttpMetadataNames.ValueTaskOfValue];

    private bool ObservesResponseStatus(SyntaxNode expression, ResponseScope scope, bool required)
    {
        if (!scope.Method.IsAsync || scope.Invocation is not { } invocation)
        {
            return true;
        }

        var declaration = HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var suspends = ResponseNodes(declaration).Any(node => node.SpanStart <= expression.Span.End
            && node.ChildTokens().Any(token => token.IsKind(SyntaxKind.AwaitKeyword)));
        if (invocation.Completion is null)
        {
            return !required || !suspends;
        }

        return suspends && (!required || StatusAtCompletion(expression, declaration, scope, invocation));
    }

    private bool StatusAtCompletion(SyntaxNode expression, SyntaxNode declaration, ResponseScope scope, ResponseInvocation invocation)
    {
        var caller = HttpSymbols.MethodImplementation(invocation.Scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var model = symbols.Compilation.GetSemanticModel(caller.SyntaxTree);
        var wait = invocation.Completion!.Syntax;
        var resets = ResponseExpressions(caller).Where(node => node.Span.End > invocation.Call.Syntax.Span.End
                && node.Span.End < wait.Span.End && !node.Span.Contains(wait.Span))
            .Where(node => IsResponseExpression(node, caller, wait, model, invocation.Scope, required: false))
            .Select(node => model.GetOperation(node, cancellationToken))
            .Where(operation => WritesResponseStatus(operation, invocation.Scope, [], mayWriteOk: true))
            .ToArray();

        return resets.Length == 0 || resets.All(operation => operation is ISimpleAssignmentOperation)
            && AwaitsReleaseAfter(expression, declaration, scope, model, caller, resets.Select(operation => operation!.Syntax));
    }

    private IOperation? ResponseAwaitedOperand(IOperation? operation)
    {
        var operand = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (operand is IInvocationOperation configure && configure.TargetMethod.Name == nameof(Task.ConfigureAwait)
            && s_awaitableTypes.Any(name => HttpSymbols.Same(symbols.Compilation.GetTypeByMetadataName(name),
                configure.TargetMethod.ContainingType.OriginalDefinition)))
        {
            return HttpOperations.ResolveLocalValue(configure.Instance, cancellationToken);
        }

        return operand;
    }
}
