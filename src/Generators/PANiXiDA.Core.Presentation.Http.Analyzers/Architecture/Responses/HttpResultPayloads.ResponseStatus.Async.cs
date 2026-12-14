using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private IInvocationOperation? CompletedResponseCall(IOperation? operation, ResponseScope scope)
    {
        var value = operation is IAwaitOperation awaited
            ? HttpOperations.AwaitedValue(awaited.Operation, symbols.Compilation, Resolve, requireSynchronousContinuation: false, cancellationToken)
            : HttpOperations.BlockingTask(operation, symbols.Compilation, Resolve, cancellationToken);
        return UnwrapResponseTask(value, scope) as IInvocationOperation;

        IOperation Resolve(IOperation operand) => ResponseArgumentOrigin(operand, scope);
    }

    private IOperation? UnwrapResponseTask(IOperation? task, ResponseScope scope)
    {
        task = HttpOperations.ResolveLocalValue(task, cancellationToken);
        while (task is IInvocationOperation call)
        {
            var receiver = HttpOperations.ValueTaskAsTaskReceiver(call, symbols.Compilation)
                ?? HttpOperations.UninterruptedWaitReceiver(call, symbols.Compilation, operand => ResponseArgumentOrigin(operand, scope))
                ?? ResponseTaskResult(HttpOperations.FrameworkUnwrappedTask(call, symbols.Compilation), depth: 1);
            if (receiver is null)
            {
                return call;
            }

            task = HttpOperations.ResolveLocalValue(receiver, cancellationToken);
        }

        return task;
    }

    private IOperation? ResponseTaskResult(IOperation? task, int depth)
    {
        var source = HttpOperations.ResolveLocalValue(task, cancellationToken);
        if (source is null)
        {
            return null;
        }

        var compilation = symbols.Compilation;
        if (source is IInvocationOperation call && HttpOperations.FrameworkUnwrappedTask(call, compilation) is { } outer)
        {
            return ResponseTaskResult(outer, depth + 1);
        }

        var result = HttpOperations.FrameworkTaskResult(source, compilation);
        return depth == 1 ? result : ResponseTaskResult(result, depth - 1);
    }

    private bool ObservesResponseStatus(SyntaxNode expression, ResponseScope scope, bool required)
    {
        if (!scope.Method.IsAsync || scope.Invocation is not { } invocation || HttpOperations.IsObservedAsyncDisposal(invocation.Call))
        {
            return true;
        }

        var declaration = HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var suspends = HttpOperations.ExecutableNodes(declaration).Any(node => HttpOperations.SuspensionStart(node) <= expression.Span.End
            && CanSuspendResponse(node, model, scope, invocation)
            && IsResponseExpression(node, declaration, expression, model, scope, required: false));
        if (invocation.DeferredEffectsOnly)
        {
            return suspends;
        }

        if (invocation.Completion is null)
        {
            return !required || !suspends;
        }

        if (!required)
        {
            return suspends;
        }

        return (suspends || CanFaultBefore(expression, declaration, model, scope))
            && StatusAtCompletion(expression, declaration, scope, invocation);
    }

    private bool CanSuspendResponse(SyntaxNode node, SemanticModel model, ResponseScope scope, ResponseInvocation invocation) =>
        invocation.DeferredEffectsOnly || invocation.Completion is null && UsesTaskAsStatementValue(invocation.Call)
            ? HttpOperations.CanSuspend(node, model, operand => ResponseArgumentOrigin(operand, scope), cancellationToken)
            : HttpOperations.IsSuspension(node);

    private static bool UsesTaskAsStatementValue(IOperation invocation) => invocation.Parent is IExpressionStatementOperation
        or IVariableInitializerOperation or ISimpleAssignmentOperation;

    private bool StatusAtCompletion(SyntaxNode expression, SyntaxNode declaration, ResponseScope scope, ResponseInvocation invocation)
    {
        var observed = invocation.ObservedInvocation;
        var caller = HttpSymbols.MethodImplementation(observed.Scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var model = symbols.Compilation.GetSemanticModel(caller.SyntaxTree);
        var wait = observed.Completion!.Syntax;
        var completed = CompletedResponseCall(observed.Completion, observed.Scope)!;
        var aggregateMembers = HttpOperations.IsTaskAggregate(completed, symbols.Compilation) ? AggregateTaskMembers(completed, observed.Scope) : [];
        var resets = ResponseExpressions(caller).Where(node => node.Span.End > observed.Call.Syntax.Span.End
                && node.Span.End < wait.Span.End && !node.Span.Contains(wait.Span))
            .Where(node => IsResponseExpression(node, caller, wait, model, observed.Scope, required: false))
            .Select(node => model.GetOperation(node, cancellationToken))
            .Where(operation => WritesResponseStatus(operation, observed.Scope, [], mayWriteOk: true)
                && !aggregateMembers.Any(member => HttpOperations.SameSyntax(member, operation!)))
            .ToArray();

        return resets.Length == 0 || resets.All(operation => operation is ISimpleAssignmentOperation)
            && AwaitsReleaseAfter(expression, declaration, scope, model, caller, resets.Select(operation => operation!.Syntax));
    }
}
