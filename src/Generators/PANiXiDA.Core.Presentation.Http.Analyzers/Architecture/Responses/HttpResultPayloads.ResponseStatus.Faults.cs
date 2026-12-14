using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool CanFaultBefore(SyntaxNode expression, SyntaxNode declaration, SemanticModel model, ResponseScope scope)
    {
        return HasResponseFault(declaration, model, scope, [], PrecedesEffect);

        bool PrecedesEffect(SyntaxNode site) => (site.Span.End < expression.SpanStart
                || expression is ExpressionSyntax && expression.Span.Contains(site.Span) && expression.Span != site.Span)
            && !RunsInFinallyAfter(expression, site) && !HandlesResponseFault(site, expression)
            && IsResponseExpression(site, declaration, expression, model, scope, required: false);
    }

    private bool ResponseHelperCanFault(ResponseInvocation invocation, List<ResponseScope> inspected) =>
        InspectResponseInvocation(invocation, inspected, target => !target.Method.IsAsync
            && InspectResponseMethod(target, inspected, declaration => HasResponseFault(declaration,
                symbols.Compilation.GetSemanticModel(declaration.SyntaxTree), target, inspected, site => !HandlesResponseFault(site, declaration))));

    private bool HasResponseFault(SyntaxNode declaration, SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, Func<SyntaxNode, bool> escapes)
    {
        if (ResponseBody(declaration, model) is not { } body)
        {
            return false;
        }

        IOperation Resolve(IOperation operation) => ResponseArgumentOrigin(operation, scope);
        return HttpOperations.BoundThrows(body, Resolve).Any(fault => escapes(fault.Syntax))
            || HttpOperations.BoundCalls(body, Resolve).Any(call => escapes(HttpOperations.SourceCallSite(call.Operation))
                && ResponseHelperCanFault(new ResponseInvocation(call.Operation, scope, matchesAnyTarget: true, sourceMethod: call.Method), inspected));
    }

    private static bool HandlesResponseFault(SyntaxNode site, SyntaxNode effect) => site.Ancestors().OfType<TryStatementSyntax>().Any(attempt =>
        attempt.Block.Span.Contains(site.Span) && !attempt.Block.Span.Contains(effect.Span)
        && attempt.Catches.Any(clause => clause is { Declaration: null, Filter: null }));
}
