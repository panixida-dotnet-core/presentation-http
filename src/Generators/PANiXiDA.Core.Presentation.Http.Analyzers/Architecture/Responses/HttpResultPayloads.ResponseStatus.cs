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
        return execution.Any(method => AccessesResponse(new ResponseScope(method), inspected));
    }

    private bool AccessesResponse(ResponseScope scope, HashSet<IMethodSymbol> inspected)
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
                AccessesResponse(reference.GetSyntax(cancellationToken), scope, inspected));
        }
        finally
        {
            inspected.Remove(definition);
        }
    }

    private bool AccessesResponse(SyntaxNode declaration, ResponseScope scope, HashSet<IMethodSymbol> inspected)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return declaration.DescendantNodes(node => node == declaration || node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ExpressionSyntax>()
            .Select(expression => model.GetOperation(expression, cancellationToken))
            .Any(operation => HttpSymbols.Same(operation?.Type, httpResponse)
                || operation is IInvocationOperation call && AccessesResponseThroughCall(new ResponseInvocation(call, scope), inspected));
    }

    private bool AccessesResponseThroughCall(ResponseInvocation invocation, HashSet<IMethodSymbol> inspected)
    {
        var call = invocation.Call;
        return call.TargetMethod.MethodKind == MethodKind.DelegateInvoke
            ? AccessesResponseThroughDelegate(HttpOperations.DelegateReceiver(call), invocation.Scope, invocation, inspected)
            : AccessesResponse(new ResponseScope(call.TargetMethod, invocation.Scope, invocation), inspected);
    }

    private bool AccessesResponseThroughDelegate(IOperation? operation, ResponseScope scope, ResponseInvocation invocation,
        HashSet<IMethodSymbol> inspected)
    {
        return HttpOperations.ResolveLocalValue(operation, cancellationToken) switch
        {
            IAnonymousFunctionOperation callback => AccessesResponse(new ResponseScope(callback.Symbol, scope, invocation), inspected),
            IMethodReferenceOperation callback => AccessesResponse(new ResponseScope(callback.Method, scope, invocation), inspected),
            IParameterReferenceOperation parameter => AccessesResponseThroughParameter(parameter, scope, invocation, inspected),
            IConditionalOperation choice => AccessesResponseThroughChoice(choice, scope, invocation, inspected),
            ISwitchExpressionOperation selection => selection.Arms.All(arm => AccessesResponseThroughDelegate(arm.Value, scope, invocation, inspected)),
            ICoalesceOperation coalesce => HttpOperations.DelegateCoalesceOperands(coalesce,
                HttpOperations.ResolveLocalValue(coalesce.Value, cancellationToken))
                .All(operand => AccessesResponseThroughDelegate(operand, scope, invocation, inspected)),
            _ => false
        };
    }

    private bool AccessesResponseThroughChoice(IConditionalOperation choice, ResponseScope scope, ResponseInvocation invocation,
        HashSet<IMethodSymbol> inspected)
    {
        if (choice.Condition.ConstantValue is { HasValue: true, Value: bool selected })
        {
            return AccessesResponseThroughDelegate(selected ? choice.WhenTrue : choice.WhenFalse, scope, invocation, inspected);
        }

        return AccessesResponseThroughDelegate(choice.WhenTrue, scope, invocation, inspected)
            && AccessesResponseThroughDelegate(choice.WhenFalse, scope, invocation, inspected);
    }

    private bool AccessesResponseThroughParameter(IParameterReferenceOperation parameter, ResponseScope scope, ResponseInvocation invocation,
        HashSet<IMethodSymbol> inspected)
    {
        if (!HttpOperations.IsUnmodified(parameter, cancellationToken))
        {
            return false;
        }

        if (scope.FindInvocation((IMethodSymbol)parameter.Parameter.ContainingSymbol) is { } source)
        {
            return source.ArgumentsFor(parameter.Parameter).Any(argument =>
                AccessesResponseThroughDelegate(argument, source.Scope, invocation, inspected));
        }

        return resolveHandlerValue?.Invoke(parameter).Operation is { } target && !HttpOperations.SameSyntax(target, parameter)
            && AccessesResponseThroughDelegate(target, scope, invocation, inspected);
    }
}
