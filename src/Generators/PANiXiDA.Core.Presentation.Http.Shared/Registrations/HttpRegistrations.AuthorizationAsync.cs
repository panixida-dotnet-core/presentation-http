using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool RunsBeforeMappingSuspends(ScopedOperation operation, SyntaxNode? registration = null)
    {
        return !MappingCanFaultBefore(operation, registration)
            && (!MappingCanSuspendBefore(operation.Scope, operation.Syntax, registration) || ObservesMappingCompletion(operation.Scope));
    }

    private bool MappingCanSuspendBefore(MappingScope scope, SyntaxNode point, SyntaxNode? registration = null)
    {
        if (!HttpSymbols.MethodImplementation(scope.Method).IsAsync)
        {
            return false;
        }

        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return HttpOperations.ExecutableNodes(declaration).Any(node => node.Span.End < point.Span.End
            && (registration is null || registration.Span.End < node.Span.End)
            && HttpOperations.CanSuspend(node, model, operand => ScopedOrigin(new ScopedOperation(scope, operand), expandFactories: false).Operation,
                cancellationToken)
            && IsReachableMappingNode(node, declaration, model, scope));
    }

    private bool ObservesMappingCompletion(MappingScope scope)
    {
        if (scope.DiscardsResult || scope.Caller is not { } caller)
        {
            return false;
        }

        var invocation = scope.Invocation!;
        var observation = BlockingMappingObservation(caller, invocation);
        if (observation is not null && !MappingCanSuspendBefore(caller, observation))
        {
            return true;
        }

        return caller.Caller is not null && (observation is not null || CompletesMappingInvocation(caller, scope)) && ObservesMappingCompletion(caller);
    }

    private SyntaxNode? BlockingMappingObservation(MappingScope caller, IInvocationOperation invocation)
    {
        var declaration = MappingDeclaration(caller);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return HttpOperations.ExecutableNodes(declaration)
            .Where(node => node is InvocationExpressionSyntax or MemberAccessExpressionSyntax)
            .FirstOrDefault(node => ObservesMappingTask(
                    HttpOperations.BlockingTask(model.GetOperation(node, cancellationToken), symbols.Compilation, cancellationToken), invocation)
                && RunsWith(node, invocation.Syntax) && !CompletionFaultMayContinueMapping(node, caller));
    }

    private bool ObservesMappingTask(IOperation? task, IInvocationOperation invocation)
    {
        return HttpOperations.SameSyntax(task, invocation)
            || task is IInvocationOperation aggregate && HttpOperations.IsTaskAggregate(aggregate, symbols.Compilation)
            && HttpOperations.AggregateTaskValues(aggregate.Arguments[0].Value, cancellationToken)
                .Any(member => ObservesMappingTask(HttpOperations.ResolveLocalValue(member, cancellationToken), invocation));
    }

    private bool CompletesMappingInvocation(MappingScope caller, MappingScope scope)
    {
        var invocation = scope.Invocation!;
        if (!HttpSymbols.MethodImplementation(caller.Method).IsAsync)
        {
            var returned = HttpOperations.ResolveLocalValue(ReturnedValue(caller), cancellationToken);
            return ObservesMappingTask(returned, invocation);
        }

        var declaration = MappingDeclaration(caller);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return HttpOperations.ExecutableNodes(declaration).OfType<AwaitExpressionSyntax>().Any(wait => RunsWith(wait, invocation.Syntax)
            && ObservesMappingTask(HttpOperations.AwaitedValue(model.GetOperation(wait.Expression, cancellationToken),
                symbols.Compilation, cancellationToken), invocation) && !CompletionFaultMayContinueMapping(wait, caller));
    }

    private SyntaxNode MappingDeclaration(MappingScope scope) => scope.Lambda?.Syntax
        ?? HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
}
