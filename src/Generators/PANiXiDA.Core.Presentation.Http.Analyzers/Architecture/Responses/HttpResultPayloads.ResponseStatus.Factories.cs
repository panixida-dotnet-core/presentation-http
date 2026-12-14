using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool InspectFactoryReturns(SyntaxNode declaration, ResponseScope scope, ResponseInvocation invocation,
        List<ResponseScope> inspected, Func<ResponseScope, bool> inspect)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var body = ResponseBody(declaration, model);
        var returned = ResponseReturnValues(body, scope).ToArray();
        var targets = returned.Where(ReturnsValue).ToArray();
        if (targets.Length > 0)
        {
            return MatchResponseTargets(targets, invocation, value => InspectResponseDelegate(value, scope, invocation, inspected, inspect));
        }

        return !invocation.MatchesAnyTarget && (returned.Length > 0 || body?.Syntax is BlockSyntax block && ExitsBeforeResponse(block, null, model))
            && !FactoryFaultMayLeaveResponse(invocation);
    }

    private IEnumerable<IOperation> ReturnedResponseValues(SyntaxNode declaration, ResponseScope scope)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return ResponseReturnValues(ResponseBody(declaration, model), scope).Where(ReturnsValue);
    }

    private IEnumerable<IOperation> ResponseReturnValues(IOperation? body, ResponseScope scope) =>
        (reachableOnly && body is not null
            ? HttpOperations.BoundReturnValues(body, symbols.Compilation, operand => ResponseArgumentOrigin(operand, scope))
            : HttpOperations.ReturnValues(body, symbols.Compilation)).OfType<IOperation>();

    private IOperation? ResponseBody(SyntaxNode declaration, SemanticModel model) => model.GetOperation(declaration, cancellationToken) switch
    {
        IAnonymousFunctionOperation callback => callback.Body,
        ILocalFunctionOperation local => local.Body,
        IMethodBodyOperation { BlockBody: { } block } => block,
        var operation => operation
    };

    private static bool ReturnsValue(IOperation value) => HttpOperations.Unwrap(value) is not IThrowOperation;

    private bool FactoryFaultMayLeaveResponse(ResponseInvocation invocation)
    {
        for (ResponseInvocation? current = invocation; current is not null; current = current.Scope.Invocation)
        {
            if (CapturesUnobservedFaults(current.Scope) || HasRecoveringResponseCatch(current))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasRecoveringResponseCatch(ResponseInvocation invocation)
    {
        var site = invocation.Completion?.Syntax ?? invocation.Call.Syntax;
        var model = symbols.Compilation.GetSemanticModel(site.SyntaxTree);
        return site.Ancestors().TakeWhile(node => node is not (BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
            .OfType<TryStatementSyntax>().Where(attempt => attempt.Block.Span.Contains(site.Span)).SelectMany(attempt => attempt.Catches)
            .Any(clause => ResponseCatchCanRun(clause, model, invocation.Scope) && !ExitsBeforeResponse(clause.Block, null, model));
    }
}
