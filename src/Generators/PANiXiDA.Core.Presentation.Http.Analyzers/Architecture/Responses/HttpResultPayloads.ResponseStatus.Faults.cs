using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool CanFaultBefore(SyntaxNode expression, SyntaxNode declaration, SemanticModel model, ResponseScope scope)
    {
        var inspected = new List<ResponseScope>();
        return ResponseNodes(declaration).Any(site => site is (ThrowStatementSyntax or ExpressionSyntax)
            && (site.Span.End < expression.SpanStart
                || expression is ExpressionSyntax && expression.Span.Contains(site.Span) && expression.Span != site.Span)
            && !RunsInFinallyAfter(expression, site) && !HandlesResponseFault(site, expression)
            && (site is ThrowStatementSyntax or ThrowExpressionSyntax ? IsReachable(site)
                : model.GetOperation(site, cancellationToken) is { } call && HttpOperations.IsSourceCall(call)
                    && !IsInsideNameOf(call) && IsReachable(site)
                    && ResponseHelperCanFault(new ResponseInvocation(call, scope, matchesAnyTarget: true), inspected)));

        bool IsReachable(SyntaxNode site) => IsResponseExpression(site, declaration, expression, model, scope, required: false);
    }

    private bool ResponseHelperCanFault(ResponseInvocation invocation, List<ResponseScope> inspected) =>
        InspectResponseInvocation(invocation, inspected, target => !target.Method.IsAsync
            && InspectResponseMethod(target, inspected, declaration => ResponseBodyCanFault(declaration, target, inspected)));

    private bool ResponseBodyCanFault(SyntaxNode declaration, ResponseScope scope, List<ResponseScope> inspected)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        if (ResponseBody(declaration, model) is not { } body)
        {
            return false;
        }

        IOperation Resolve(IOperation operation) => ResponseArgumentOrigin(operation, scope);
        return HttpOperations.BoundThrows(body, Resolve).Any(fault => !HandlesResponseFault(fault.Syntax, declaration))
            || HttpOperations.BoundCalls(body, Resolve).Any(call => !HandlesResponseFault(call.Syntax, declaration)
                && ResponseHelperCanFault(new ResponseInvocation(call, scope, matchesAnyTarget: true), inspected));
    }

    private static bool IsInsideNameOf(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is INameOfOperation)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HandlesResponseFault(SyntaxNode site, SyntaxNode effect) => site.Ancestors().OfType<TryStatementSyntax>().Any(attempt =>
        attempt.Block.Span.Contains(site.Span) && !attempt.Block.Span.Contains(effect.Span)
        && attempt.Catches.Any(clause => clause is { Declaration: null, Filter: null }));
}
