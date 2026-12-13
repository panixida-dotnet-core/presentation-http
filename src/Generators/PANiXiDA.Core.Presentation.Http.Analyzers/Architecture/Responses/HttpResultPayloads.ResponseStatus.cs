using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool AccessesResponse(IReadOnlyList<IMethodSymbol> execution)
    {
        var inspected = new List<ResponseScope>();
        return execution.Any(method => AccessesResponse(new ResponseScope(method, resolver: resolveHandlerValue), inspected));
    }

    private bool AccessesResponse(ResponseScope scope, List<ResponseScope> inspected) =>
        InspectResponseMethod(scope, inspected, declaration => AccessesResponse(declaration, scope, inspected));

    private bool AccessesResponse(SyntaxNode declaration, ResponseScope scope, List<ResponseScope> inspected)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return declaration.DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ExpressionSyntax>()
            .Select(expression => model.GetOperation(expression, cancellationToken))
            .Any(operation => HttpSymbols.Same(operation?.Type, httpResponse)
                || operation is IInvocationOperation call && InspectResponseInvocation(new ResponseInvocation(call, scope), inspected,
                    target => AccessesResponse(target, inspected)));
    }

    private bool InspectResponseMethod(ResponseScope scope, List<ResponseScope> inspected, Func<SyntaxNode, bool> inspect)
    {
        var method = scope.Method;
        if (!HttpOperations.CanInspectImplementation(method, symbols.Compilation)
            || scope.Invocation is { } invocation && inspected.Any(active => SameResponseInvocation(active, method, invocation)))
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
