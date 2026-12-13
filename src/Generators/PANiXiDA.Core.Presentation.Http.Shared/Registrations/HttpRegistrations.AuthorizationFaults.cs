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
        var asynchronous = HttpSymbols.MethodImplementation(scope.Method).IsAsync;
        return MappingFaultsBefore(scope, policy.Syntax, registration).Any(fault =>
            FaultMayContinueMapping(fault.Site, scope, fault.Type) || asynchronous && !ObservesMappingCompletion(scope));
    }

    private IEnumerable<(SyntaxNode Site, ITypeSymbol? Type)> MappingFaultsBefore(MappingScope scope, SyntaxNode? policy = null, SyntaxNode? registration = null)
    {
        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var local = MappingBodies(scope).SelectMany(body => HttpOperations.BoundThrows(body, operand => BoundMappingOperand(scope, operand)))
            .Where(thrown => OccursBetween(thrown.Syntax, registration, policy))
            .Select(thrown => (Site: thrown.Syntax, (HttpOperations.Unwrap(thrown.Exception) as IObjectCreationOperation)?.Type));
        var nested = scope.Helpers.Values.SelectMany(helpers => helpers)
            .Where(helper => !HttpSymbols.MethodImplementation(helper.Method).IsAsync && OccursBetween(helper.Invocation!.Syntax, registration, policy))
            .SelectMany(helper => MappingFaultsBefore(helper).Select(fault => (Site: helper.Invocation!.Syntax, fault.Type)));

        return local.Concat(nested).Where(fault => !CaughtBeforeMappingPolicy(fault.Site, policy, declaration, model, fault.Type));
    }

    private static bool OccursBetween(SyntaxNode site, SyntaxNode? registration, SyntaxNode? policy) =>
        (registration is null || registration.Span.End < site.Span.End) && (policy is null || site.Span.End < policy.Span.End);

    private bool IsReachableMappingNode(SyntaxNode node, SyntaxNode declaration, SemanticModel model, MappingScope scope)
    {
        return node.Ancestors().TakeWhile(ancestor => ancestor != declaration)
            .Select(ancestor => model.GetOperation(ancestor, cancellationToken)).OfType<IConditionalOperation>()
            .All(conditional => conditional.Condition.Syntax.Span.Contains(node.Span)
                || HttpOperations.BoundBoolean(conditional.Condition, operand => BoundMappingOperand(scope, operand)) is not bool selected
                || conditional.WhenTrue.Syntax.Span.Contains(node.Span) == selected);
    }

    private bool CaughtBeforeMappingPolicy(SyntaxNode thrown, SyntaxNode? policy, SyntaxNode declaration, SemanticModel model, ITypeSymbol? faultType) => thrown.Ancestors()
        .TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>().Any(attempt =>
            attempt.Block.Span.Contains(thrown.Span) && (policy is null || !attempt.Block.Span.Contains(policy.Span))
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
