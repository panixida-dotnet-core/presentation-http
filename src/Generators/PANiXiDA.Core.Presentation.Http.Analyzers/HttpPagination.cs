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
        var returned = SuccessValues(handler, registration.Handler, symbols, [], context.CancellationToken).ToArray();
        var pages = returned.OfType<ITypeSymbol>().Where(type => IsPage(type, symbols)).ToArray();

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

    private static IEnumerable<ITypeSymbol?> SuccessValues(IMethodSymbol method, IOperation? handler, HttpSymbols symbols,
        IReadOnlyList<IMethodSymbol> visited, CancellationToken cancellationToken)
    {
        if (visited.Any(previous => HttpSymbols.Same(previous.OriginalDefinition, method.OriginalDefinition)))
        {
            return [];
        }

        IMethodSymbol[] path = [.. visited, method];
        if (handler is IAnonymousFunctionOperation lambda)
        {
            return Returns(lambda.Body, symbols, path, cancellationToken);
        }

        return method.DeclaringSyntaxReferences.SelectMany(reference =>
        {
            var declaration = reference.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
            return model.GetOperation(declaration, cancellationToken) switch
            {
                IMethodBodyOperation body => Returns(body, symbols, path, cancellationToken),
                ILocalFunctionOperation local => Returns(local.Body, symbols, path, cancellationToken),
                _ => []
            };
        });
    }

    private static IEnumerable<ITypeSymbol?> Returns(IOperation? operation, HttpSymbols symbols, IReadOnlyList<IMethodSymbol> visited, CancellationToken cancellationToken)
    {
        return operation switch
        {
            null or IAnonymousFunctionOperation or ILocalFunctionOperation => [],
            IReturnOperation result => Success(result.ReturnedValue, symbols, visited, cancellationToken),
            _ => operation.ChildOperations.SelectMany(child => Returns(child, symbols, visited, cancellationToken))
        };
    }

    private static IEnumerable<ITypeSymbol?> Success(IOperation? operation, HttpSymbols symbols, IReadOnlyList<IMethodSymbol> visited, CancellationToken cancellationToken)
    {
        return HttpOperations.Unwrap(operation) switch
        {
            IConversionOperation { Conversion: { IsReference: true, IsImplicit: true } } conversion =>
                Success(conversion.Operand, symbols, visited, cancellationToken),
            IConversionOperation conversion when conversion.Type is INamedTypeSymbol union
                && union.MetadataName.StartsWith("Results`", StringComparison.Ordinal)
                && HttpSymbols.Same(union.OriginalDefinition, symbols.Compilation.GetTypeByMetadataName(
                    "Microsoft.AspNetCore.Http.HttpResults." + union.MetadataName)) =>
                Success(conversion.Operand, symbols, visited, cancellationToken),
            IInvocationOperation call when call.TargetMethod.Name == "FromResult"
                && (HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task"))
                    || HttpOperations.IsDeclaredBy(call, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask"))) =>
                Success(HttpOperations.Argument(call, "result")?.Value, symbols, visited, cancellationToken),
            IObjectCreationOperation creation when HttpSymbols.Same(creation.Type?.OriginalDefinition,
                symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1")) =>
                Success(creation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "result")?.Value, symbols, visited, cancellationToken),
            IInvocationOperation call when IsOk(call.TargetMethod, symbols) =>
                [TypedPayload(call.TargetMethod, symbols, visited)],
            IInvocationOperation call when call.TargetMethod.Name == "ToHttpResult" && HttpOperations.IsDeclaredBy(call, symbols.ResultMapper) =>
                HttpOperations.ResolveLocalValue(HttpOperations.Argument(call, "onSuccess")?.Value, cancellationToken) switch
                {
                    IAnonymousFunctionOperation callback => Returns(callback.Body, symbols, visited, cancellationToken),
                    IMethodReferenceOperation callback when IsOk(callback.Method, symbols) =>
                        [TypedPayload(callback.Method, symbols, visited)],
                    IMethodReferenceOperation callback => SuccessValues(callback.Method, callback, symbols, visited, cancellationToken),
                    _ => []
                },
            IConditionalOperation conditional => Success(conditional.WhenTrue, symbols, visited, cancellationToken)
                .Concat(Success(conditional.WhenFalse, symbols, visited, cancellationToken)),
            ISwitchExpressionOperation choice => choice.Arms.SelectMany(arm => Success(arm.Value, symbols, visited, cancellationToken)),
            IAwaitOperation awaited => Success(AwaitedValue(awaited.Operation, symbols, cancellationToken), symbols, visited, cancellationToken),
            ILocalReferenceOperation local => Success(HttpOperations.LocalValue(local, cancellationToken), symbols, visited, cancellationToken),
            _ => []
        };
    }

    private static IOperation? AwaitedValue(IOperation operation, HttpSymbols symbols, CancellationToken cancellationToken)
    {
        var value = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (value is not IInvocationOperation { TargetMethod.Name: "ConfigureAwait" } call)
        {
            return value;
        }

        var type = call.TargetMethod.ContainingType.OriginalDefinition;
        return HttpSymbols.Same(type, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1"))
            || HttpSymbols.Same(type, symbols.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1"))
            ? call.Instance
            : value;
    }

    private static bool IsOk(IMethodSymbol method, HttpSymbols symbols)
    {
        return method.Name == "Ok" && (HttpSymbols.Same(method.ContainingType, symbols.TypedResults)
            || HttpSymbols.Same(method.ContainingType, symbols.Results));
    }

    private static ITypeSymbol? TypedPayload(IMethodSymbol ok, HttpSymbols symbols, IReadOnlyList<IMethodSymbol> path)
    {
        return HttpSymbols.Same(ok.ContainingType, symbols.TypedResults) && ok.TypeArguments.Length == 1
            ? Substitute(ok.TypeArguments[0], symbols.Compilation, path, path.Count - 1)
            : null;
    }

    private static ITypeSymbol Substitute(ITypeSymbol type, Compilation compilation, IReadOnlyList<IMethodSymbol> path, int scope)
    {
        if (type is ITypeParameterSymbol parameter)
        {
            return SubstituteParameter(parameter, compilation, path, scope);
        }

        if (type is IArrayTypeSymbol array)
        {
            var element = Substitute(array.ElementType, compilation, path, scope);
            return HttpSymbols.Same(element, array.ElementType) ? type : compilation.CreateArrayTypeSymbol(element, array.Rank);
        }

        if (type is not INamedTypeSymbol named || scope < 0)
        {
            return type;
        }

        var definition = named.ConstructedFrom;
        if (named.ContainingType is { } container && Substitute(container, compilation, path, scope) is INamedTypeSymbol bound
            && !HttpSymbols.Same(container, bound))
        {
            definition = bound.GetTypeMembers(named.Name, named.Arity)
                .FirstOrDefault(member => HttpSymbols.Same(member.OriginalDefinition, named.OriginalDefinition)) ?? definition;
        }

        if (named.Arity == 0)
        {
            return definition;
        }

        var arguments = named.TypeArguments.Select(argument => Substitute(argument, compilation, path, scope)).ToArray();
        return HttpSymbols.Same(definition, named.ConstructedFrom) && arguments.SequenceEqual(named.TypeArguments, SymbolEqualityComparer.Default)
            ? named : definition.Construct(arguments);
    }

    private static ITypeSymbol SubstituteParameter(ITypeParameterSymbol parameter, Compilation compilation,
        IReadOnlyList<IMethodSymbol> path, int scope)
    {
        for (var index = scope; index >= 0; index--)
        {
            if (FindTypeArgument(parameter, path[index]) is { } argument)
            {
                return Substitute(argument, compilation, path, index - 1);
            }
        }

        return parameter;
    }

    private static ITypeSymbol? FindTypeArgument(ITypeParameterSymbol parameter, IMethodSymbol method)
    {
        if (HttpSymbols.Same(method.OriginalDefinition, parameter.DeclaringMethod?.OriginalDefinition))
        {
            return method.TypeArguments[parameter.Ordinal];
        }

        for (var owner = method.ContainingType; owner is not null; owner = owner.ContainingType)
        {
            if (HttpSymbols.Same(owner.OriginalDefinition, parameter.DeclaringType?.OriginalDefinition))
            {
                return owner.TypeArguments[parameter.Ordinal];
            }
        }

        return null;
    }
}
