using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool PendingResetMayWin(SyntaxNode expression, SemanticModel model, ResponseScope scope, List<ResponseScope> inspected)
    {
        var declaration = HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var candidates = ResponseExpressions(declaration).Where(node => node.Span.End <= expression.Span.End
            && IsResponseExpression(node, declaration, scope.ReturnSite, model, scope, required: false))
            .Select(node => model.GetOperation(node, cancellationToken)).OfType<IOperation>().ToArray();
        var observed = candidates.Where(operation => IsResponseExpression(operation.Syntax, declaration, expression, model, scope, required: true))
            .Select(operation => CompletedResponseCall(operation, scope)).OfType<IInvocationOperation>().ToArray();

        return candidates.OfType<IInvocationOperation>().Any(call => call.Syntax.Span.End < expression.Span.End
            && !observed.Any(completed => CompletesResponseCall(completed, call, scope))
            && InvocationWritesResponseStatus(new ResponseInvocation(call, scope, matchesAnyTarget: true, deferredEffectsOnly: true), inspected));
    }

    private bool CompletesResponseCall(IInvocationOperation observation, IInvocationOperation call, ResponseScope scope) => HttpOperations.SameSyntax(observation, call)
        || HttpOperations.IsTaskAggregate(observation, symbols.Compilation) && AggregateTaskMembers(observation, scope).OfType<IInvocationOperation>()
            .Any(member => CompletesResponseCall(member, call, scope));
}
