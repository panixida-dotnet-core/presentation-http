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
        return path.Execution.Any(method => AccessesResponse(new ResponseScope(method, resolver: resolveHandlerValue), inspected, path.ReturnSite));
    }

    private bool AccessesResponse(ResponseScope scope, List<ResponseScope> inspected, SyntaxNode? returnSite = null) =>
        InspectResponseMethod(scope, inspected, declaration => AccessesResponse(declaration, scope, inspected, returnSite));

    private bool AccessesResponse(SyntaxNode declaration, ResponseScope scope, List<ResponseScope> inspected, SyntaxNode? returnSite)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return declaration.DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ExpressionSyntax>()
            .Where(expression => !reachableOnly || IsRequiredResponseExpression(expression, declaration, returnSite, model, scope))
            .Select(expression => model.GetOperation(expression, cancellationToken))
            .Any(operation => ReadsOrSetsResponse(operation, scope)
                || operation is IInvocationOperation call && InspectResponseInvocation(new ResponseInvocation(call, scope), inspected,
                    target => AccessesResponse(target, inspected)));
    }

    private bool ReadsOrSetsResponse(IOperation? operation, ResponseScope scope)
    {
        if (!reachableOnly)
        {
            return HttpSymbols.Same(operation?.Type, httpResponse);
        }

        return operation is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Property.Name: StatusCodeProperty } property } status
            && HttpSymbols.Same(property.Property.ContainingType, httpResponse)
            && ResponseArgumentOrigin(status.Value, scope).ConstantValue is { HasValue: true, Value: int code }
            && code != HttpConventions.OkStatusCode;
    }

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
