using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool CanFaultBefore(SyntaxNode expression, SyntaxNode declaration, SemanticModel model, ResponseScope scope)
    {
        return HasResponseFault(declaration, model, scope, [], PrecedesEffect, (site, type) => !HandlesResponseFault(site, expression, model, scope, type));

        bool PrecedesEffect(SyntaxNode site) => (site.Span.End < expression.SpanStart
                || expression is ExpressionSyntax && expression.Span.Contains(site.Span) && expression.Span != site.Span)
            && !RunsInFinallyAfter(expression, site)
            && IsResponseExpression(site, declaration, expression, model, scope, required: false);
    }

    private bool ResponseHelperCanFault(ResponseInvocation invocation, List<ResponseScope> inspected, Func<HttpOperations.FaultType, bool> escapes,
        bool awaitsResult) => InspectResponseInvocation(invocation, inspected, target => awaitsResult
            ? ObservedResponseSourceCanFault(target, inspected, escapes) : ResponseTargetCanFault(target, invocation.Scope, inspected, escapes));

    private bool ObservedResponseSourceCanFault(ResponseScope target, List<ResponseScope> inspected, Func<HttpOperations.FaultType, bool> escapes) =>
        InspectResponseMethod(target, inspected, declaration => ObservedResponseMethodCanFault(declaration, target, inspected, escapes, default)
            || !HttpSymbols.MethodImplementation(target.Method).IsAsync && ObservedResponseBodyCanFault(declaration,
                symbols.Compilation.GetSemanticModel(declaration.SyntaxTree), target, inspected, escapes));

    private bool DelegateFaultEscapesResponse(ResponseScope target, ResponseInvocation invocation, List<ResponseScope> inspected)
    {
        var site = invocation.Call.Syntax;
        var caller = invocation.Scope;
        var declaration = HttpSymbols.MethodImplementation(caller.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var model = symbols.Compilation.GetSemanticModel(site.SyntaxTree);
        return ResponseTargetCanFault(target, caller, inspected, type => !HandlesResponseFault(site, declaration, model, caller, type));
    }

    private bool ResponseTargetCanFault(ResponseScope target, ResponseScope caller, List<ResponseScope> inspected,
        Func<HttpOperations.FaultType, bool> escapes) => !HttpSymbols.MethodImplementation(target.Method).IsAsync
        && !inspected.Append(caller).Any(active => HttpOperations.SuppressesTypeInitializer(target.Method, active.Method))
        && InspectResponseMethod(target, inspected, declaration =>
        {
            var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
            return HasResponseFault(declaration, model, target, inspected, _ => true,
                (site, type) => !HandlesResponseFault(site, declaration, model, target, type)
                    && escapes(HttpOperations.PropagatedFault(target.Method, type, symbols.Compilation)));
        });

    private bool HasResponseFault(SyntaxNode declaration, SemanticModel model, ResponseScope scope, List<ResponseScope> inspected,
        Func<SyntaxNode, bool> reachesFault, Func<SyntaxNode, HttpOperations.FaultType, bool> escapes)
    {
        return HttpOperations.ConstructorInitializers(scope.Method, symbols.Compilation, cancellationToken)
            .Concat(new[] { ResponseBody(declaration, model) }.OfType<IOperation>()).Any(ContainsFault);

        IOperation Resolve(IOperation operation) => ResponseArgumentOrigin(operation, scope);

        bool ContainsFault(IOperation operation) => HttpOperations.BoundThrows(operation, Resolve).Any(fault => reachesFault(fault.Syntax)
                && escapes(fault.Syntax, HttpOperations.ThrownType(fault, symbols.Compilation, Resolve)))
            || HttpOperations.BoundCalls(operation, symbols.Compilation, Resolve).Any(CallCanFault)
            || HttpOperations.BoundTaskObservations(operation, Resolve).Any(observation => reachesFault(observation.Syntax)
                && ResponseObservationCanFault(observation, scope, inspected, type => escapes(observation.Syntax, type)));

        bool CallCanFault((IOperation Operation, IMethodSymbol Method, bool AwaitsResult) call)
        {
            var site = HttpOperations.SourceCallSite(call.Operation);
            return reachesFault(site) && ResponseHelperCanFault(new ResponseInvocation(call.Operation, scope, call.Method), inspected,
                type => escapes(site, type), call.AwaitsResult);
        }
    }

    private bool HandlesResponseFault(SyntaxNode site, SyntaxNode effect, SemanticModel model, ResponseScope scope, HttpOperations.FaultType type) =>
        HttpOperations.IsFilterEvaluation(site)
        || site.Ancestors().OfType<TryStatementSyntax>().Any(attempt => attempt.Block.Span.Contains(site.Span) && !attempt.Block.Span.Contains(effect.Span)
            && attempt.Catches.Any(clause => HttpOperations.CatchMatchesFault(clause, model, type, cancellationToken)
                && HttpOperations.CatchFilterValue(clause, model, operand => ResponseArgumentOrigin(operand, scope), cancellationToken) is true));
}
