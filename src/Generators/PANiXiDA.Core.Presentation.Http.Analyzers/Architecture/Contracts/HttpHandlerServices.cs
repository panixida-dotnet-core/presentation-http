using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;

internal sealed class HttpHandlerServices(HttpSymbols symbols, CancellationToken cancellationToken)
{
    private const string FromBodyMetadata = "IFromBodyMetadata";
    private const string FromFormMetadata = "IFromFormMetadata";
    private const string FromHeaderMetadata = "IFromHeaderMetadata";
    private const string FromQueryMetadata = "IFromQueryMetadata";
    private const string FromRouteMetadata = "IFromRouteMetadata";
    private const string OptionsNamespace = "Microsoft.Extensions.Options";
    private const string ServiceTypeArgument = "serviceType";
    private const string ServiceArgument = "service";
    private const string ServiceKeyArgument = "serviceKey";
    private const string AddSingleton = "AddSingleton";
    private const string AddScoped = "AddScoped";
    private const string AddTransient = "AddTransient";
    private const string AddKeyedSingleton = "AddKeyedSingleton";
    private const string AddKeyedScoped = "AddKeyedScoped";
    private const string AddKeyedTransient = "AddKeyedTransient";
    private const string TryAddSingleton = "TryAddSingleton";
    private const string TryAddScoped = "TryAddScoped";
    private const string TryAddTransient = "TryAddTransient";
    private const string TryAddKeyedSingleton = "TryAddKeyedSingleton";
    private const string TryAddKeyedScoped = "TryAddKeyedScoped";
    private const string TryAddKeyedTransient = "TryAddKeyedTransient";

    private static readonly HashSet<string> s_registrationNames = new(StringComparer.Ordinal)
    {
        AddSingleton, AddScoped, AddTransient, AddKeyedSingleton, AddKeyedScoped, AddKeyedTransient,
        TryAddSingleton, TryAddScoped, TryAddTransient, TryAddKeyedSingleton, TryAddKeyedScoped, TryAddKeyedTransient
    };

    private static readonly string[] s_requestMetadata =
    [
        FromBodyMetadata, FromFormMetadata, FromHeaderMetadata, FromQueryMetadata, FromRouteMetadata
    ];

    private readonly INamedTypeSymbol?[] requestMetadata = [.. s_requestMetadata.Select(name =>
        symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.AspNetHttpMetadataNamespace + HttpMetadataNames.NamespaceSeparator + name))];
    private readonly INamedTypeSymbol? parameterObject = symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.AsParametersAttribute);
    private readonly INamedTypeSymbol enumerable = symbols.Compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);
    private readonly INamedTypeSymbol? logger = symbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.GenericLogger);
    private readonly Lazy<HashSet<ITypeSymbol>> registered = new(() => FindRegistrations(symbols.Compilation, cancellationToken));

    internal bool IsService(IParameterSymbol parameter)
    {
        var attributes = parameter.GetAttributes().Select(attribute => attribute.AttributeClass).OfType<INamedTypeSymbol>().ToArray();
        if (attributes.Any(type => HttpSymbols.Same(type, parameterObject) || requestMetadata.Any(metadata => HttpSymbols.Implements(type, metadata))))
        {
            return false;
        }

        if (attributes.Any(type => HttpSymbols.Implements(type, symbols.FromServiceMetadata) || HttpSymbols.Same(type, symbols.FromKeyedServices)))
        {
            return true;
        }

        if (parameter.Type is not INamedTypeSymbol named)
        {
            return registered.Value.Contains(parameter.Type);
        }

        return HttpSymbols.Same(named.OriginalDefinition, enumerable)
            || HttpSymbols.Same(named.OriginalDefinition, logger)
            || named.ContainingNamespace.ToDisplayString() == OptionsNamespace
            || registered.Value.Contains(named) || registered.Value.Contains(named.OriginalDefinition);
    }

    private static HashSet<ITypeSymbol> FindRegistrations(Compilation compilation, CancellationToken cancellationToken)
    {
        var registered = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var services = compilation.GetTypeByMetadataName(HttpMetadataNames.ServiceCollectionServiceExtensions);
        var tryServices = compilation.GetTypeByMetadataName(HttpMetadataNames.ServiceCollectionDescriptorExtensions);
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
                    ?? (HttpOperations.Unwrap(HttpOperations.Argument(call, ServiceTypeArgument)?.Value
                        ?? HttpOperations.Argument(call, ServiceArgument)!.Value) as ITypeOfOperation)?.TypeOperand;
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
        return HttpOperations.Argument(call, ServiceKeyArgument) is { } key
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

        return s_registrationNames.Contains(name);
    }
}
