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
        return MappingBodies(scope).SelectMany(body => HttpOperations.BoundSuspensions(body, Resolve))
            .Any(node => OccursBetween(HttpOperations.SuspensionSite(node), registration, point)
                && HttpOperations.CanSuspend(node, model, Resolve, cancellationToken));

        IOperation Resolve(IOperation operation) => BoundMappingOperand(scope, operation);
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
                    HttpOperations.BlockingTask(model.GetOperation(node, cancellationToken), symbols.Compilation,
                        operand => BoundMappingOperand(caller, operand), cancellationToken), invocation, caller)
                && RunsWith(node, invocation.Syntax) && !FaultMayContinueMapping(node, caller));
    }

    private bool ObservesMappingTask(IOperation? task, IInvocationOperation invocation, MappingScope caller, int resultDepth = 0)
    {
        if (HttpOperations.SameSyntax(task, invocation))
        {
            return true;
        }

        var compilation = symbols.Compilation;
        if (resultDepth > 0 && task is not null && HttpOperations.FrameworkTaskResult(task, compilation) is { } result)
        {
            return ObservesMappingTask(HttpOperations.ResolveLocalValue(result, cancellationToken), invocation, caller, resultDepth - 1);
        }

        if (task is not IInvocationOperation call)
        {
            return false;
        }

        if (HttpOperations.FrameworkUnwrappedTask(call, compilation) is { } outer)
        {
            return ObservesMappingTask(HttpOperations.ResolveLocalValue(outer, cancellationToken), invocation, caller, resultDepth + 1);
        }

        var original = HttpOperations.ValueTaskAsTaskReceiver(call, compilation)
            ?? HttpOperations.UninterruptedWaitReceiver(call, compilation, operand => BoundMappingOperand(caller, operand));
        if (original is not null)
        {
            return ObservesMappingTask(HttpOperations.ResolveLocalValue(original, cancellationToken), invocation, caller, resultDepth);
        }

        return resultDepth == 0 && HttpOperations.IsTaskAggregate(call, compilation)
            && HttpOperations.AggregateTaskValues(HttpOperations.AggregateTaskArgument(call), cancellationToken)
                .Any(member => ObservesMappingTask(HttpOperations.ResolveLocalValue(member, cancellationToken), invocation, caller));
    }

    private bool CompletesMappingInvocation(MappingScope caller, MappingScope scope)
    {
        var invocation = scope.Invocation!;
        if (!HttpSymbols.MethodImplementation(caller.Method).IsAsync)
        {
            var returned = HttpOperations.ResolveLocalValue(ReturnedValue(caller), cancellationToken);
            return ObservesMappingTask(returned, invocation, caller);
        }

        var declaration = MappingDeclaration(caller);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return HttpOperations.ExecutableNodes(declaration).OfType<AwaitExpressionSyntax>().Any(wait => RunsWith(wait, invocation.Syntax)
            && ObservesMappingTask(HttpOperations.AwaitedValue(model.GetOperation(wait.Expression, cancellationToken),
                symbols.Compilation, operand => BoundMappingOperand(caller, operand), requireSynchronousContinuation: false, cancellationToken), invocation, caller)
            && !FaultMayContinueMapping(wait, caller));
    }

    private SyntaxNode MappingDeclaration(MappingScope scope) => scope.Lambda?.Syntax
        ?? HttpOperations.ImplementationDeclarations(scope.Method)[0].GetSyntax(cancellationToken);
}
