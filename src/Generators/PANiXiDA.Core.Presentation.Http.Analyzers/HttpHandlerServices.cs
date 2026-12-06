using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

internal sealed class HttpHandlerServices(HttpSymbols symbols, CancellationToken cancellationToken)
{
    private static readonly string[] s_requestMetadata =
    [
        "IFromBodyMetadata", "IFromFormMetadata", "IFromHeaderMetadata", "IFromQueryMetadata", "IFromRouteMetadata"
    ];

    private readonly INamedTypeSymbol?[] requestMetadata = [.. s_requestMetadata.Select(name =>
        symbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.Metadata." + name))];
    private readonly INamedTypeSymbol? parameterObject = symbols.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.AsParametersAttribute");
    private readonly INamedTypeSymbol enumerable = symbols.Compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);
    private readonly INamedTypeSymbol? logger = symbols.Compilation.GetTypeByMetadataName("Microsoft.Extensions.Logging.ILogger`1");
    private readonly Lazy<HashSet<ITypeSymbol>> registered = new(() => FindRegistrations(symbols.Compilation, cancellationToken));

    internal bool IsService(IParameterSymbol parameter)
    {
        var attributes = parameter.GetAttributes();
        if (attributes.Any(attribute => attribute.AttributeClass is { } type
            && (HttpSymbols.Same(type, parameterObject) || requestMetadata.Any(metadata => HttpSymbols.Implements(type, metadata)))))
        {
            return false;
        }

        if (attributes.Any(attribute => attribute.AttributeClass is { } type
            && (HttpSymbols.Implements(type, symbols.FromServiceMetadata) || HttpSymbols.Same(type, symbols.FromKeyedServices))))
        {
            return true;
        }

        if (parameter.Type is not INamedTypeSymbol named)
        {
            return false;
        }

        return HttpSymbols.Same(named.OriginalDefinition, enumerable)
            || HttpSymbols.Same(named.OriginalDefinition, logger)
            || named.ContainingNamespace.ToDisplayString() == "Microsoft.Extensions.Options"
            || registered.Value.Contains(named) || registered.Value.Contains(named.OriginalDefinition);
    }

    private static HashSet<ITypeSymbol> FindRegistrations(Compilation compilation, CancellationToken cancellationToken)
    {
        var registered = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var services = compilation.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions");
        var tryServices = compilation.GetTypeByMetadataName("Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions");
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var invocation in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (!HasRegistrationName(invocation.Expression)
                    || model.GetOperation(invocation, cancellationToken) is not IInvocationOperation call
                    || !(HttpOperations.IsDeclaredBy(call, services) || HttpOperations.IsDeclaredBy(call, tryServices))
                    || HasServiceKey(call))
                {
                    continue;
                }

                var service = call.TargetMethod.TypeArguments.FirstOrDefault()
                    ?? (HttpOperations.Unwrap(HttpOperations.Argument(call, "serviceType")?.Value) as ITypeOfOperation)?.TypeOperand;
                if (service is not null)
                {
                    registered.Add(service is INamedTypeSymbol { IsUnboundGenericType: true } open ? open.OriginalDefinition : service);
                }
            }
        }

        return registered;
    }

    private static bool HasServiceKey(IInvocationOperation call)
    {
        return HttpOperations.Argument(call, "serviceKey") is { } key
            && key.Value.ConstantValue is not { HasValue: true, Value: null };
    }

    private static bool HasRegistrationName(ExpressionSyntax expression)
    {
        var name = expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => string.Empty
        };

        return name is "AddSingleton" or "AddScoped" or "AddTransient" or "AddKeyedSingleton" or "AddKeyedScoped" or "AddKeyedTransient"
            or "TryAddSingleton" or "TryAddScoped" or "TryAddTransient" or "TryAddKeyedSingleton" or "TryAddKeyedScoped" or "TryAddKeyedTransient";
    }
}
