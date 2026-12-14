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

    private IEnumerable<(SyntaxNode Site, MappingFaultType Type)> MappingFaultsBefore(MappingScope scope, SyntaxNode? policy = null, SyntaxNode? registration = null)
    {
        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var local = MappingBodies(scope).SelectMany(body => HttpOperations.BoundThrows(body, operand => BoundMappingOperand(scope, operand)))
            .Where(thrown => OccursBetween(thrown.Syntax, registration, policy))
            .Select(thrown => (Site: thrown.Syntax, Type: MappingExceptionType(thrown, scope)));
        var nested = SynchronousFaultSources(scope, registration, policy)
            .SelectMany(helper => MappingFaultsBefore(helper).Select(fault => (Site: HttpOperations.SourceCallSite(helper.Call!), fault.Type)));

        return local.Concat(nested).Where(fault => !CaughtBeforeMappingPolicy(fault.Site, policy, declaration, model, fault.Type));
    }

    private static bool OccursBetween(SyntaxNode site, SyntaxNode? registration, SyntaxNode? policy) =>
        (registration is null || registration.Span.End < site.Span.End) && (policy is null || site.Span.End < policy.Span.End);

    private MappingFaultType MappingExceptionType(IThrowOperation thrown, MappingScope scope)
    {
        if (HttpOperations.Unwrap(thrown.Exception) is not { } exception)
        {
            return default;
        }

        var value = BoundMappingOperand(scope, exception);
        if (value.ConstantValue is { HasValue: true, Value: null })
        {
            return new MappingFaultType(symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.NullReferenceException), isExact: true);
        }

        return new MappingFaultType(value.Type, value is IObjectCreationOperation);
    }

    private bool CaughtBeforeMappingPolicy(SyntaxNode thrown, SyntaxNode? policy, SyntaxNode declaration, SemanticModel model, MappingFaultType faultType) => thrown.Ancestors()
        .TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>().Any(attempt =>
            attempt.Block.Span.Contains(thrown.Span) && (policy is null || !attempt.Block.Span.Contains(policy.Span))
            && attempt.Catches.Any(clause => clause.Filter is null && CatchMatchesFault(clause, model, faultType)));

    private bool FaultMayContinueMapping(SyntaxNode observation, MappingScope scope, MappingFaultType faultType = default)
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

    private readonly struct MappingFaultType(ITypeSymbol? type, bool isExact)
    {
        internal ITypeSymbol? Type { get; } = type;
        internal bool IsExact { get; } = isExact;
    }
}
