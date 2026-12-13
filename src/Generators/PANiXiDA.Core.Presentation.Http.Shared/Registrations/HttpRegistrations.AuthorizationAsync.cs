using System.Runtime.CompilerServices;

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
        return HttpSymbols.MethodImplementation(scope.Method).IsAsync && HttpOperations.ExecutableNodes(MappingDeclaration(scope)).Any(node =>
            node.Span.End < point.Span.End && (registration is null || registration.Span.End < node.Span.End) && CanSuspendMapping(node, scope));
    }

    private bool CanSuspendMapping(SyntaxNode node, MappingScope scope)
    {
        if (!HttpOperations.IsSuspension(node))
        {
            return false;
        }

        if (node is not AwaitExpressionSyntax wait)
        {
            return true;
        }

        var model = symbols.Compilation.GetSemanticModel(wait.SyntaxTree);
        var operand = HttpOperations.AwaitedValue(model.GetOperation(wait.Expression, cancellationToken), symbols.Compilation, cancellationToken);
        return operand is null || !IsCompletedMappingTask(ScopedOrigin(new ScopedOperation(scope, operand), expandFactories: false).Operation);
    }

    private bool IsCompletedMappingTask(IOperation operation) => operation switch
    {
        IPropertyReferenceOperation { Property: { IsStatic: true, Name: nameof(Task.CompletedTask) } property } =>
            HttpOperations.IsFrameworkAwaitable(property.ContainingType, symbols.Compilation),
        IInvocationOperation { TargetMethod: { IsStatic: true, Name: nameof(Task.FromResult) } method } =>
            HttpOperations.IsFrameworkAwaitable(method.ContainingType, symbols.Compilation),
        _ => false
    };

    private bool ObservesMappingCompletion(MappingScope scope)
    {
        if (scope.DiscardsResult || scope.Caller is not { } caller)
        {
            return false;
        }

        var invocation = scope.Invocation!;
        var observation = HttpOperations.Invocations(MappingDeclaration(caller), symbols.Compilation, includeNestedFunctions: false, cancellationToken)
            .FirstOrDefault(wait => ObservesMappingTask(BlockingMappingTask(wait), invocation) && RunsWith(wait.Syntax, invocation.Syntax));
        if (observation is not null && !MappingCanSuspendBefore(caller, observation.Syntax))
        {
            return true;
        }

        return caller.Caller is not null && (observation is not null || CompletesMappingInvocation(caller, scope)) && ObservesMappingCompletion(caller);
    }

    private bool ObservesMappingTask(IOperation? task, IInvocationOperation invocation)
    {
        return HttpOperations.SameSyntax(task, invocation)
            || task is IInvocationOperation aggregate && HttpOperations.IsTaskWhenAll(aggregate, symbols.Compilation)
            && HttpOperations.AggregateTaskValues(aggregate.Arguments[0].Value, cancellationToken)
                .Any(member => ObservesMappingTask(HttpOperations.ResolveLocalValue(member, cancellationToken), invocation));
    }

    private IOperation? BlockingMappingTask(IInvocationOperation call)
    {
        if (call.TargetMethod.Name == nameof(Task.Wait) && call.TargetMethod.Parameters.IsEmpty
            && HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.Task)))
        {
            return HttpOperations.ResolveLocalValue(call.Instance, cancellationToken);
        }

        return call.TargetMethod.Name == nameof(TaskAwaiter.GetResult)
            && HttpOperations.ResolveLocalValue(call.Instance, cancellationToken) is IInvocationOperation awaiter
            && awaiter.TargetMethod.Name == nameof(Task.GetAwaiter)
            && HttpOperations.IsFrameworkAwaitable(awaiter.TargetMethod.ContainingType, symbols.Compilation)
            ? HttpOperations.ResolveLocalValue(awaiter.Instance, cancellationToken) : null;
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
                symbols.Compilation, cancellationToken), invocation));
    }

    private SyntaxNode MappingDeclaration(MappingScope scope) => scope.Lambda?.Syntax
        ?? HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
}
