using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool AccessesResponse(IReadOnlyList<IMethodSymbol> execution)
    {
        var inspected = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        return execution.Any(method => AccessesResponse(new ResponseScope(method, resolver: resolveHandlerValue), inspected));
    }

    private bool AccessesResponse(ResponseScope scope, HashSet<IMethodSymbol> inspected) =>
        InspectResponseMethod(scope, inspected, declaration => AccessesResponse(declaration, scope, inspected));

    private bool AccessesResponse(SyntaxNode declaration, ResponseScope scope, HashSet<IMethodSymbol> inspected)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return declaration.DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ExpressionSyntax>()
            .Select(expression => model.GetOperation(expression, cancellationToken))
            .Any(operation => HttpSymbols.Same(operation?.Type, httpResponse)
                || operation is IInvocationOperation call && InspectResponseInvocation(new ResponseInvocation(call, scope), inspected,
                    target => AccessesResponse(target, inspected)));
    }

    private bool InspectResponseMethod(ResponseScope scope, HashSet<IMethodSymbol> inspected, Func<SyntaxNode, bool> inspect)
    {
        var method = scope.Method;
        var definition = HttpSymbols.MethodDefinition(method);
        if (!HttpOperations.CanInspectImplementation(method, symbols.Compilation) || !inspected.Add(definition))
        {
            return false;
        }

        try
        {
            return HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences.Any(reference =>
                inspect(reference.GetSyntax(cancellationToken)));
        }
        finally
        {
            inspected.Remove(definition);
        }
    }
}
