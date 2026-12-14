using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool MappingCanFaultBefore(ScopedOperation policy, SyntaxNode? registration)
    {
        var scope = policy.Scope;
        var asynchronous = HttpSymbols.MethodImplementation(scope.Method).IsAsync;
        return scope.PrecedingDelegateTargets.Any(EarlierDelegateTargetCanFault)
            || MappingFaultsBefore(scope, policy.Syntax, registration).Any(fault => !EntersPolicyFinally(fault.Site, policy.Syntax)
                && (FaultMayContinueMapping(fault.Site, scope, fault.Type) || asynchronous && !ObservesMappingCompletion(scope)));
    }

    private static bool EntersPolicyFinally(SyntaxNode fault, SyntaxNode policy) => policy.Ancestors()
        .TakeWhile(node => node is not (BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
        .OfType<FinallyClauseSyntax>()
        .Any(clause => clause.Parent!.Span.Contains(fault.Span) && !clause.Span.Contains(fault.Span));

    private bool EarlierDelegateTargetCanFault(MappingScope target) => !HttpSymbols.MethodImplementation(target.Method).IsAsync
        && MappingFaultsBefore(target).Any(fault => FaultMayContinueMapping(target.Invocation!.Syntax, target.Caller!,
            HttpOperations.PropagatedFault(target.Method, fault.Type, symbols.Compilation)));

    private IEnumerable<(SyntaxNode Site, HttpOperations.FaultType Type)> MappingFaultsBefore(MappingScope scope, SyntaxNode? policy = null, SyntaxNode? registration = null)
    {
        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        IOperation Resolve(IOperation operation) => BoundMappingOperand(scope, operation);
        var local = MappingFaultBodies(scope).SelectMany(body => HttpOperations.BoundThrows(body, Resolve))
            .Where(thrown => OccursBetween(thrown.Syntax, registration, policy))
            .Select(thrown => (Site: thrown.Syntax, Type: HttpOperations.ThrownType(thrown, symbols.Compilation, Resolve)));
        var nested = MappingFaultSources(scope, registration, policy)
            .SelectMany(helper => MappingSourceFaultTypes(helper.Scope, helper.AwaitsResult).Select(fault => (
                Site: HttpOperations.SourceCallSite(helper.Scope.Call!),
                Type: HttpOperations.PropagatedFault(helper.Scope.Method, fault, symbols.Compilation))));

        return local.Concat(nested).Concat(ObservedMappingFaults(scope, registration, policy)).Where(fault => !HttpOperations.IsFilterEvaluation(fault.Site)
            && !CaughtBeforeMappingPolicy(fault.Site, policy, declaration, model, scope, fault.Type));
    }

    private static bool OccursBetween(SyntaxNode site, SyntaxNode? registration, SyntaxNode? policy) =>
        (registration is null || registration.Span.End < site.Span.End) && (policy is null || site.Span.End < policy.Span.End);

    private bool CaughtBeforeMappingPolicy(SyntaxNode thrown, SyntaxNode? policy, SyntaxNode declaration, SemanticModel model,
        MappingScope scope, HttpOperations.FaultType faultType) => thrown.Ancestors()
        .TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>().Any(attempt =>
            attempt.Block.Span.Contains(thrown.Span) && (policy is null || !attempt.Block.Span.Contains(policy.Span))
            && RecoversMappingFault(attempt, model, scope, faultType, requireContinuation: policy is not null));

    private bool FaultMayContinueMapping(SyntaxNode observation, MappingScope scope, HttpOperations.FaultType faultType = default)
    {
        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var catches = observation.Ancestors().TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>()
            .Where(attempt => attempt.Block.Span.Contains(observation.Span)).SelectMany(attempt => PossibleCatches(attempt, model, scope, faultType));
        if (catches.Any(result => CatchMayContinueMapping(result.Clause, model)))
        {
            return true;
        }

        return scope.Caller is { } caller && !HttpSymbols.MethodImplementation(scope.Method).IsAsync
            && FaultMayContinueMapping(scope.Invocation!.Syntax, caller, faultType);
    }

    private static bool CatchMayContinueMapping(CatchClauseSyntax clause, SemanticModel model)
    {
        var flow = model.AnalyzeControlFlow(clause.Block);
        return flow.EndPointIsReachable || !flow.ExitPoints.IsEmpty;
    }
}
