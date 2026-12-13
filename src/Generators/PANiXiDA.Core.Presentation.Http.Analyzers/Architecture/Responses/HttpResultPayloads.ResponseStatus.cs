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
        return execution.Any(method => AccessesResponse(method, inspected));
    }

    private bool AccessesResponse(IMethodSymbol method, HashSet<IMethodSymbol> inspected)
    {
        var definition = HttpSymbols.MethodDefinition(method);
        if (!HttpOperations.CanInspectImplementation(method, symbols.Compilation) || !inspected.Add(definition))
        {
            return false;
        }

        try
        {
            return HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences.Any(reference =>
                AccessesResponse(reference.GetSyntax(cancellationToken), inspected));
        }
        finally
        {
            inspected.Remove(definition);
        }
    }

    private bool AccessesResponse(SyntaxNode declaration, HashSet<IMethodSymbol> inspected)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return declaration.DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ExpressionSyntax>()
            .Select(expression => model.GetOperation(expression, cancellationToken))
            .Any(operation => HttpSymbols.Same(operation?.Type, httpResponse)
                || operation is IInvocationOperation call && AccessesResponseThroughCall(call, inspected));
    }

    private bool AccessesResponseThroughCall(IInvocationOperation call, HashSet<IMethodSymbol> inspected)
    {
        return call.TargetMethod.MethodKind == MethodKind.DelegateInvoke
            ? AccessesResponseThroughDelegate(HttpOperations.DelegateReceiver(call), inspected)
            : AccessesResponse(call.TargetMethod, inspected);
    }

    private bool AccessesResponseThroughDelegate(IOperation? operation, HashSet<IMethodSymbol> inspected)
    {
        return HttpOperations.ResolveLocalValue(operation, cancellationToken) switch
        {
            IAnonymousFunctionOperation callback => AccessesResponse(callback.Symbol, inspected),
            IMethodReferenceOperation callback => AccessesResponse(callback.Method, inspected),
            IConditionalOperation choice => AccessesResponseThroughChoice(choice, inspected),
            ISwitchExpressionOperation selection => selection.Arms.All(arm => AccessesResponseThroughDelegate(arm.Value, inspected)),
            ICoalesceOperation coalesce => HttpOperations.DelegateCoalesceOperands(coalesce,
                HttpOperations.ResolveLocalValue(coalesce.Value, cancellationToken))
                .All(operand => AccessesResponseThroughDelegate(operand, inspected)),
            _ => false
        };
    }

    private bool AccessesResponseThroughChoice(IConditionalOperation choice, HashSet<IMethodSymbol> inspected)
    {
        if (choice.Condition.ConstantValue is { HasValue: true, Value: bool selected })
        {
            return AccessesResponseThroughDelegate(selected ? choice.WhenTrue : choice.WhenFalse, inspected);
        }

        return AccessesResponseThroughDelegate(choice.WhenTrue, inspected) && AccessesResponseThroughDelegate(choice.WhenFalse, inspected);
    }
}
