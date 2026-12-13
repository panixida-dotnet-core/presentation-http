using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private const string StatusCodeProperty = "StatusCode";

    private bool AccessesResponse(ResultPath path)
    {
        var inspected = new List<ResponseScope>();
        var scopes = path.Execution.Select(method => new ResponseScope(method, resolver: resolveHandlerValue));
        return reachableOnly
            ? scopes.Aggregate(false, (nonOk, scope) => AccessesResponse(scope, inspected, path.ReturnSite)
                || nonOk && !MayRestoreOk(scope, inspected, path.ReturnSite))
            : scopes.Any(scope => AccessesResponse(scope, inspected, path.ReturnSite));
    }

    private bool AccessesResponse(ResponseScope scope, List<ResponseScope> inspected, SyntaxNode? returnSite = null) =>
        InspectResponseMethod(scope, inspected, declaration => AccessesResponse(declaration, scope, inspected, returnSite));

    private bool AccessesResponse(SyntaxNode declaration, ResponseScope scope, List<ResponseScope> inspected, SyntaxNode? returnSite)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        if (reachableOnly)
        {
            return ResponseExpressions(declaration).OrderBy(expression => expression.Span.End).ThenByDescending(expression => expression.SpanStart)
                .Aggregate(false, (nonOk, expression) => ResponseStatusAfter(expression, declaration, returnSite, model, scope, inspected, nonOk));
        }

        return ResponseExpressions(declaration)
            .Select(expression => model.GetOperation(expression, cancellationToken))
            .Any(operation => HttpSymbols.Same(operation?.Type, httpResponse)
                || operation is IInvocationOperation call && InspectResponseInvocation(new ResponseInvocation(call, scope), inspected,
                    target => AccessesResponse(target, inspected)));
    }

    private bool ResponseStatusAfter(ExpressionSyntax expression, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        var operation = model.GetOperation(expression, cancellationToken);
        if (IsResponseExpression(expression, declaration, returnSite, model, scope, required: true)
            && WritesResponseStatus(operation, scope, inspected, returnSite, mayWriteOk: false))
        {
            return true;
        }

        return nonOk && !(IsResponseExpression(expression, declaration, returnSite, model, scope, required: false)
            && WritesResponseStatus(operation, scope, inspected, returnSite, mayWriteOk: true));
    }

    private bool MayRestoreOk(ResponseScope scope, List<ResponseScope> inspected, SyntaxNode? returnSite) =>
        InspectResponseMethod(scope, inspected, declaration =>
        {
            var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
            return ResponseExpressions(declaration).Any(expression => IsResponseExpression(expression, declaration, returnSite, model, scope, required: false)
                && WritesResponseStatus(model.GetOperation(expression, cancellationToken), scope, inspected, returnSite, mayWriteOk: true));
        });

    private bool WritesResponseStatus(IOperation? operation, ResponseScope scope, List<ResponseScope> inspected, SyntaxNode? returnSite, bool mayWriteOk)
    {
        if (operation is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Property.Name: StatusCodeProperty } property } status
            && HttpSymbols.Same(property.Property.ContainingType, httpResponse))
        {
            return ResponseArgumentOrigin(status.Value, scope).ConstantValue is { HasValue: true, Value: int code }
                ? (code == HttpConventions.OkStatusCode) == mayWriteOk : mayWriteOk;
        }

        return operation is IInvocationOperation call
            && InspectResponseInvocation(new ResponseInvocation(call, scope, matchesAnyTarget: mayWriteOk, returnSite: returnSite), inspected,
                target => mayWriteOk ? MayRestoreOk(target, inspected, returnSite) : AccessesResponse(target, inspected, returnSite));
    }

    private static IEnumerable<ExpressionSyntax> ResponseExpressions(SyntaxNode declaration) => ResponseNodes(declaration).OfType<ExpressionSyntax>();

    private static IEnumerable<SyntaxNode> ResponseNodes(SyntaxNode declaration) => declaration
        .DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax));

    private bool InspectResponseMethod(ResponseScope scope, List<ResponseScope> inspected, Func<SyntaxNode, bool> inspect)
    {
        var method = scope.Method;
        if (!HttpOperations.CanInspectImplementation(method, symbols.Compilation)
            || scope.Invocation is { } invocation && inspected.Any(active => SameResponseInvocation(active, scope, invocation)))
        {
            return false;
        }

        inspected.Add(scope);
        try
        {
            return HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences.Any(reference =>
                inspect(reference.GetSyntax(cancellationToken)));
        }
        finally
        {
            inspected.RemoveAt(inspected.Count - 1);
        }
    }
}
