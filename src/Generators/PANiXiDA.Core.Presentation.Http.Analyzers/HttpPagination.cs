using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal static class HttpPagination
{
    internal static void Analyze(SymbolAnalysisContext context, HttpSymbols symbols, HttpRegistrations.Registration registration,
        IMethodSymbol handler, IEnumerable<IInvocationOperation> produces)
    {
        if (symbols.PageParameters is null || symbols.PageResult is null)
        {
            return;
        }

        var hasParameters = handler.Parameters.Any(parameter => HttpSymbols.Same(parameter.Type, symbols.PageParameters));
        var declaredPages = produces.SelectMany(call => call.TargetMethod.TypeArguments.Concat(
                call.Arguments.Where(argument => argument.Parameter?.Name == "responseType").Select(argument => HttpOperations.Unwrap(argument.Value))
                    .OfType<ITypeOfOperation>().Select(typeOf => typeOf.TypeOperand))
            .Where(type => IsPage(type, symbols))
            .Select(type => new { Type = type, IsOk = HttpOperations.Argument(call, "statusCode")?.Value.ConstantValue is { HasValue: true, Value: 200 } }))
            .ToArray();
        var declared = declaredPages.Where(page => page.IsOk).Select(page => page.Type).ToArray();
        var returned = SuccessValues(handler, registration.Handler, symbols, context.CancellationToken, []).ToArray();
        var pages = returned.Where(call => call.TypeArguments.Length == 1 && IsPage(call.TypeArguments[0], symbols))
            .Select(call => call.TypeArguments[0]).ToArray();

        if (hasParameters
            ? declared.Length == 0 || declared.Length != declaredPages.Length || pages.Length == 0 || pages.Length != returned.Length
                || declared.Any(type => !pages.Any(page => HttpSymbols.Same(page, type)))
                || pages.Any(type => !declared.Any(page => HttpSymbols.Same(page, type)))
            : declaredPages.Length > 0 || pages.Length > 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.Pagination, registration.Call.Syntax.GetLocation(), handler.Name));
        }
    }

    private static bool IsPage(ITypeSymbol type, HttpSymbols symbols)
    {
        if (IsPageResult(type, symbols))
        {
            return true;
        }

        IPropertySymbol? page = null;
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>().Where(property =>
                !property.IsStatic && !property.IsIndexer && property.GetMethod?.DeclaredAccessibility == Accessibility.Public
                    && IsPageResult(property.Type, symbols)))
            {
                if (page is not null && (page.Name != property.Name || !HttpSymbols.Same(page.Type, property.Type)))
                {
                    return false;
                }

                page ??= property;
            }
        }

        return page is not null;
    }

    private static bool IsPageResult(ITypeSymbol type, HttpSymbols symbols)
    {
        return HttpSymbols.Same(type.OriginalDefinition, symbols.PageResult);
    }

    private static IEnumerable<IMethodSymbol> SuccessValues(IMethodSymbol method, IOperation? handler, HttpSymbols symbols,
        CancellationToken cancellationToken, IEnumerable<IMethodSymbol> visited)
    {
        if (visited.Any(previous => HttpSymbols.Same(previous.OriginalDefinition, method.OriginalDefinition)))
        {
            return [];
        }

        var path = visited.Concat([method]);
        if (handler is IAnonymousFunctionOperation lambda)
        {
            return Returns(lambda.Body, symbols, cancellationToken, path);
        }

        return method.DeclaringSyntaxReferences.SelectMany(reference =>
        {
            var declaration = reference.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
            return model.GetOperation(declaration, cancellationToken) switch
            {
                IMethodBodyOperation body => Returns(body, symbols, cancellationToken, path),
                ILocalFunctionOperation local => Returns(local.Body, symbols, cancellationToken, path),
                _ => []
            };
        });
    }

    private static IEnumerable<IMethodSymbol> Returns(IOperation? operation, HttpSymbols symbols, CancellationToken cancellationToken, IEnumerable<IMethodSymbol> visited)
    {
        return operation switch
        {
            null or IAnonymousFunctionOperation or ILocalFunctionOperation => [],
            IReturnOperation result => Success(result.ReturnedValue, symbols, cancellationToken, visited),
            _ => operation.ChildOperations.SelectMany(child => Returns(child, symbols, cancellationToken, visited))
        };
    }

    private static IEnumerable<IMethodSymbol> Success(IOperation? operation, HttpSymbols symbols, CancellationToken cancellationToken, IEnumerable<IMethodSymbol> visited)
    {
        return HttpOperations.Unwrap(operation) switch
        {
            IConversionOperation conversion when conversion.Type is INamedTypeSymbol union
                && union.MetadataName.StartsWith("Results`", StringComparison.Ordinal)
                && HttpSymbols.Same(union.OriginalDefinition, symbols.Compilation.GetTypeByMetadataName(
                    "Microsoft.AspNetCore.Http.HttpResults." + union.MetadataName)) =>
                Success(conversion.Operand, symbols, cancellationToken, visited),
            IInvocationOperation call when call.TargetMethod.Name == "FromResult"
                && (HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task"))
                    || HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask"))) =>
                Success(HttpOperations.Argument(call, "result")?.Value, symbols, cancellationToken, visited),
            IObjectCreationOperation creation when HttpSymbols.Same(creation.Type?.OriginalDefinition,
                symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1")) =>
                Success(creation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "result")?.Value, symbols, cancellationToken, visited),
            IInvocationOperation call when call.TargetMethod.Name == "Ok" && HttpOperations.IsDeclaredBy(call, symbols.TypedResults) =>
                [call.TargetMethod],
            IInvocationOperation call when call.TargetMethod.Name == "ToHttpResult" && HttpOperations.IsDeclaredBy(call, symbols.ResultMapper) =>
                HttpOperations.Unwrap(HttpOperations.Argument(call, "onSuccess")?.Value) switch
                {
                    IAnonymousFunctionOperation callback => Returns(callback.Body, symbols, cancellationToken, visited),
                    IMethodReferenceOperation callback when callback.Method.Name == "Ok"
                        && HttpSymbols.Same(callback.Method.ContainingType, symbols.TypedResults) => [callback.Method],
                    IMethodReferenceOperation callback => SuccessValues(callback.Method, callback, symbols, cancellationToken, visited),
                    _ => []
                },
            IConditionalOperation conditional => Success(conditional.WhenTrue, symbols, cancellationToken, visited)
                .Concat(Success(conditional.WhenFalse, symbols, cancellationToken, visited)),
            ISwitchExpressionOperation choice => choice.Arms.SelectMany(arm => Success(arm.Value, symbols, cancellationToken, visited)),
            IAwaitOperation awaited => Success(awaited.Operation, symbols, cancellationToken, visited),
            ILocalReferenceOperation local => Success(HttpOperations.LocalValue(local, cancellationToken), symbols, cancellationToken, visited),
            _ => []
        };
    }
}
