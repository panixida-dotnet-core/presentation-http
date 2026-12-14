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
            .Any(node => OccursBetween(node, registration, point) && HttpOperations.CanSuspend(node, model, Resolve, cancellationToken));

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
                        operand => BoundMappingOperand(caller, operand), cancellationToken), invocation)
                && RunsWith(node, invocation.Syntax) && !FaultMayContinueMapping(node, caller));
    }

    private bool ObservesMappingTask(IOperation? task, IInvocationOperation invocation)
    {
        return HttpOperations.SameSyntax(task, invocation)
            || task is IInvocationOperation aggregate && HttpOperations.IsTaskAggregate(aggregate, symbols.Compilation)
            && HttpOperations.AggregateTaskValues(HttpOperations.AggregateTaskArgument(aggregate), cancellationToken)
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
                symbols.Compilation, operand => BoundMappingOperand(caller, operand), requireSynchronousContinuation: false, cancellationToken), invocation)
            && !FaultMayContinueMapping(wait, caller));
    }

    private SyntaxNode MappingDeclaration(MappingScope scope) => scope.Lambda?.Syntax
        ?? HttpOperations.ImplementationDeclarations(scope.Method)[0].GetSyntax(cancellationToken);
}
