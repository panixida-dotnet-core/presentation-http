using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ForwardedCompletionWritesStatus(ResponseScope scope, ResponseInvocation invocation, List<ResponseScope> inspected)
    {
        return InspectResponseMethod(scope, inspected, declaration =>
        {
            var returned = HttpSymbols.SingleOrDefaultIfUnique(ReturnedResponseValues(declaration, scope));
            var (call, origin) = ResolveForwardedTask(returned, scope);
            if (call is null)
            {
                return false;
            }

            var after = ReferenceEquals(scope, origin) ? call.Syntax.Span.End : declaration.SpanStart;
            return (invocation.MatchesAnyTarget || !MayResetAfterTaskStarted(declaration, after, scope, inspected))
                && InvocationWritesResponseStatus(invocation.ForwardCompletion(call, origin), inspected);
        });
    }

    private (IInvocationOperation? Call, ResponseScope Scope) ResolveForwardedTask(IOperation? operation, ResponseScope scope)
    {
        var current = UnwrapResponseTask(operation, scope);
        while (current is IParameterReferenceOperation parameter)
        {
            var (bound, origin) = ResolveResponseArgument(parameter, scope);
            if (HttpOperations.SameSyntax(parameter, bound))
            {
                break;
            }

            current = UnwrapResponseTask(bound, origin);
            scope = origin;
        }

        return (current as IInvocationOperation, scope);
    }

    private bool MayResetAfterTaskStarted(SyntaxNode declaration, int after, ResponseScope scope, List<ResponseScope> inspected)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return ResponseExpressions(declaration).Any(expression => expression.Span.End > after
            && WritesResponseStatus(model.GetOperation(expression, cancellationToken), scope, inspected, mayWriteOk: true));
    }
}
