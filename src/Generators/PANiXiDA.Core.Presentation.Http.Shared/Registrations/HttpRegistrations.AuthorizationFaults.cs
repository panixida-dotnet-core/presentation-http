using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool MappingCanFaultBefore(ScopedOperation policy, SyntaxNode? registration)
    {
        var scope = policy.Scope;
        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var asynchronous = HttpSymbols.MethodImplementation(scope.Method).IsAsync;
        return HttpOperations.ExecutableNodes(declaration).Any(node => node is (ThrowStatementSyntax or ThrowExpressionSyntax)
            && node.Span.End < policy.Syntax.Span.End && (registration is null || registration.Span.End < node.Span.End)
            && IsReachableMappingNode(node, declaration, model, scope)
            && FaultCanSkipPolicy(node, policy, declaration, model, asynchronous));
    }

    private bool FaultCanSkipPolicy(SyntaxNode thrown, ScopedOperation policy, SyntaxNode declaration, SemanticModel model, bool asynchronous)
    {
        var operation = (IThrowOperation)model.GetOperation(thrown, cancellationToken)!;
        var faultType = (HttpOperations.Unwrap(operation.Exception) as IObjectCreationOperation)?.Type;
        return !CaughtBeforeMappingPolicy(thrown, policy.Syntax, declaration, model, faultType)
            && (asynchronous || FaultMayContinueMapping(thrown, policy.Scope, faultType));
    }

    private bool IsReachableMappingNode(SyntaxNode node, SyntaxNode declaration, SemanticModel model, MappingScope scope)
    {
        return node.Ancestors().TakeWhile(ancestor => ancestor != declaration)
            .Select(ancestor => model.GetOperation(ancestor, cancellationToken)).OfType<IConditionalOperation>()
            .All(conditional => conditional.Condition.Syntax.Span.Contains(node.Span)
                || HttpOperations.BoundBoolean(conditional.Condition, operand => BoundMappingOperand(scope, operand)) is not bool selected
                || conditional.WhenTrue.Syntax.Span.Contains(node.Span) == selected);
    }

    private bool CaughtBeforeMappingPolicy(SyntaxNode thrown, SyntaxNode policy, SyntaxNode declaration, SemanticModel model, ITypeSymbol? faultType) => thrown.Ancestors()
        .TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>().Any(attempt =>
            attempt.Block.Span.Contains(thrown.Span) && !attempt.Block.Span.Contains(policy.Span)
            && attempt.Catches.Any(clause => clause.Filter is null && CatchMatchesFault(clause, model, faultType)));

    private bool FaultMayContinueMapping(SyntaxNode observation, MappingScope scope, ITypeSymbol? faultType = null)
    {
        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var catches = observation.Ancestors().TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>()
            .Where(attempt => attempt.Block.Span.Contains(observation.Span)).SelectMany(attempt => PossibleCatches(attempt, model, faultType));
        if (catches.Any(clause => CatchMayContinueMapping(clause, model, scope)))
        {
            return true;
        }

        return scope.Caller is { } caller && !HttpSymbols.MethodImplementation(scope.Method).IsAsync
            && FaultMayContinueMapping(scope.Invocation!.Syntax, caller, faultType);
    }

    private bool CatchMayContinueMapping(CatchClauseSyntax clause, SemanticModel model, MappingScope scope)
    {
        if (clause.Filter is { } filter && model.GetOperation(filter.FilterExpression, cancellationToken) is { } condition
            && ScopedOrigin(new ScopedOperation(scope, condition), expandFactories: false).Operation.ConstantValue.Value is false)
        {
            return false;
        }

        var flow = model.AnalyzeControlFlow(clause.Block);
        return flow.EndPointIsReachable || !flow.ExitPoints.IsEmpty;
    }
}
