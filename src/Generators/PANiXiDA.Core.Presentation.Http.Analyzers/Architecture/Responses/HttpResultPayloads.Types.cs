using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private const string ResultUnionPrefix = "Results`";
    private const string EmptyResultProperty = "Empty";

    private IEnumerable<Payload> TypedResultPayloads(IOperation? result, ResultPath path)
    {
        if (result?.Type is not { } type || result.ConstantValue is { HasValue: true, Value: null })
        {
            return [];
        }

        if (result is IPropertyReferenceOperation { Property.Name: EmptyResultProperty } reference
            && HttpSymbols.Same(reference.Property.ContainingType, symbols.Results))
        {
            return Payloads(null, !AccessesResponse(path.Execution), false);
        }

        return PayloadsFromType(BindType(type, path), path);
    }

    private IEnumerable<Payload> PayloadsFromType(ITypeSymbol type, ResultPath? path = null)
    {
        var result = ResultType(type);
        if (result is INamedTypeSymbol union && IsResultUnion(union))
        {
            return union.TypeArguments.SelectMany(alternative => PayloadsFromType(alternative, path));
        }

        var isTypedOk = HttpSymbols.Same(result.OriginalDefinition, typedOkOfValue) || HttpSymbols.Same(result, typedOk);
        var isHttpOk = isTypedOk || path is { } resultPath && HttpSymbols.Same(result, emptyResult) && !AccessesResponse(resultPath.Execution);
        return Payloads(ResultValueType(result), isHttpOk, isTypedOk);
    }

    private bool AccessesResponse(IReadOnlyList<IMethodSymbol> execution)
    {
        var inspected = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        return execution.Any(method => AccessesResponse(method, inspected));
    }

    private bool AccessesResponse(IMethodSymbol method, HashSet<IMethodSymbol> inspected)
    {
        return HttpOperations.CanInspectImplementation(method, symbols.Compilation) && inspected.Add(HttpSymbols.MethodDefinition(method))
            && HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences.Any(reference =>
                AccessesResponse(reference.GetSyntax(cancellationToken), inspected));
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
        if (call.TargetMethod.MethodKind != MethodKind.DelegateInvoke)
        {
            return AccessesResponse(call.TargetMethod, inspected);
        }

        return HttpOperations.ResolveLocalValue(HttpOperations.DelegateReceiver(call), cancellationToken) switch
        {
            IAnonymousFunctionOperation callback => AccessesResponse(callback.Symbol, inspected),
            IMethodReferenceOperation callback => AccessesResponse(callback.Method, inspected),
            _ => false
        };
    }

    private bool IsResultUnion(INamedTypeSymbol type)
    {
        return type.MetadataName.StartsWith(ResultUnionPrefix, StringComparison.Ordinal)
            && HttpSymbols.Same(type.OriginalDefinition, symbols.Compilation.GetTypeByMetadataName(
                HttpMetadataNames.AspNetHttpResultsNamespace + HttpMetadataNames.NamespaceSeparator + type.MetadataName));
    }

    private ITypeSymbol? ResultValueType(ITypeSymbol type)
    {
        return type.AllInterfaces.FirstOrDefault(contract => HttpSymbols.Same(contract.OriginalDefinition, valueResult))?.TypeArguments[0];
    }

    private IOperation? AwaitedValue(IOperation operation)
    {
        var value = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (value is not IInvocationOperation { TargetMethod.Name: nameof(Task.ConfigureAwait) } call)
        {
            return value;
        }

        return IsAwaitable(call.TargetMethod.ContainingType) ? call.Instance : value;
    }

    private bool IsAwaitable(INamedTypeSymbol type)
    {
        return HttpSymbols.Same(type.OriginalDefinition, task) || HttpSymbols.Same(type.OriginalDefinition, valueTask);
    }

    private ITypeSymbol ResultType(ITypeSymbol type)
    {
        return type is INamedTypeSymbol named && IsAwaitable(named) ? named.TypeArguments[0] : type;
    }
}
