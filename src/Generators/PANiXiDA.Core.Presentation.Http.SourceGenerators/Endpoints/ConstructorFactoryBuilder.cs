using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.SourceGenerators.Endpoints;

internal static class ConstructorFactoryBuilder
{
    private const string ConstructorCall = "new {0}({1})";
    private const string KeyedService = "GetKeyedService(services, typeof({0}), {1})";
    private const string RequiredKeyedService = "GetRequiredKeyedService<{0}>(services, {1})";
    private const string OptionalService = "services.GetService(typeof({0}))";
    private const string RequiredService = "GetRequiredService<{0}>(services)";
    private const string DefaultValue = "default({0})";
    private const string TypedValue = "({0}){1}";
    private const string ServiceWithDefault = "({0})({1} ?? (object?){2})!";
    private const string ArgumentSeparator = ", ";
    private const string ServiceProvider = HttpMetadataNames.GlobalNamespacePrefix
        + HttpMetadataNames.DependencyInjectionNamespace + ".ServiceProviderServiceExtensions.";
    private const string KeyedServiceProvider = HttpMetadataNames.GlobalNamespacePrefix
        + HttpMetadataNames.DependencyInjectionNamespace + ".ServiceProviderKeyedServiceExtensions.";

    internal static string? Build(
        SourceProductionContext context,
        Compilation compilation,
        INamedTypeSymbol type,
        DiagnosticDescriptor ambiguousConstructor,
        DiagnosticDescriptor unsupportedConstructor)
    {
        var constructors = type.InstanceConstructors
            .Where(item => item.DeclaredAccessibility == Accessibility.Public)
            .ToArray();
        var attribute = compilation.GetTypeByMetadataName(
            HttpMetadataNames.ActivatorUtilitiesConstructorAttribute);
        var marked = constructors
            .Where(item => item.GetAttributes()
                .Any(value => SymbolEqualityComparer.Default.Equals(value.AttributeClass, attribute)))
            .ToArray();
        IMethodSymbol? constructor = null;
        if (marked.Length == 1)
        {
            constructor = marked[0];
        }
        else if (marked.Length == 0 && constructors.Length == 1)
        {
            constructor = constructors[0];
        }

        if (constructor is null)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ambiguousConstructor,
                type.Locations[0],
                type.ToDisplayString()));
            return null;
        }

        if (constructor.Parameters.Any(parameter => parameter.RefKind != RefKind.None
                || parameter.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer
                || parameter.Type.IsRefLikeType
                || !compilation.IsSymbolAccessibleWithin(parameter.Type, compilation.Assembly))
            || HasUninitializedRequiredMembers(type, constructor, compilation))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                unsupportedConstructor,
                constructor.Locations[0],
                type.ToDisplayString()));
            return null;
        }

        var arguments = new List<string>();
        foreach (var parameter in constructor.Parameters)
        {
            var argument = BuildArgument(parameter, compilation);
            if (argument is null)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    unsupportedConstructor,
                    parameter.Locations[0],
                    type.ToDisplayString()));
                return null;
            }

            arguments.Add(argument);
        }

        return string.Format(CultureInfo.InvariantCulture, ConstructorCall,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), string.Join(ArgumentSeparator, arguments));
    }

    private static string? BuildArgument(
        IParameterSymbol parameter,
        Compilation compilation)
    {
        var typeName = parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var serviceKeyAttribute = compilation.GetTypeByMetadataName(
            HttpMetadataNames.ServiceKeyAttribute);
        if (parameter.GetAttributes()
            .Any(value => SymbolEqualityComparer.Default.Equals(value.AttributeClass, serviceKeyAttribute)))
        {
            return null;
        }

        var keyedAttribute = compilation.GetTypeByMetadataName(
            HttpMetadataNames.FromKeyedServicesAttribute);
        var keyed = parameter
            .GetAttributes()
            .FirstOrDefault(value => SymbolEqualityComparer.Default.Equals(value.AttributeClass, keyedAttribute));
        string resolve;
        if (keyed is not null)
        {
            if (keyed.ConstructorArguments.Length != 1
                || keyed.ConstructorArguments[0].Kind is TypedConstantKind.Error or TypedConstantKind.Array)
            {
                return null;
            }

            var key = keyed.ConstructorArguments[0].ToCSharpString();
            var format = parameter.HasExplicitDefaultValue ? KeyedService : RequiredKeyedService;
            resolve = KeyedServiceProvider + string.Format(CultureInfo.InvariantCulture, format, typeName, key);
        }
        else
        {
            var format = parameter.HasExplicitDefaultValue ? OptionalService : ServiceProvider + RequiredService;
            resolve = string.Format(CultureInfo.InvariantCulture, format, typeName);
        }

        if (!parameter.HasExplicitDefaultValue)
        {
            return resolve;
        }

        var defaultValue = parameter.ExplicitDefaultValue is null
            ? string.Format(CultureInfo.InvariantCulture, DefaultValue, typeName)
            : string.Format(CultureInfo.InvariantCulture, TypedValue, typeName,
                Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatPrimitive(parameter.ExplicitDefaultValue,
                    quoteStrings: true, useHexadecimalNumbers: false));
        return string.Format(CultureInfo.InvariantCulture, ServiceWithDefault, typeName, resolve, defaultValue);
    }

    private static bool HasUninitializedRequiredMembers(
        INamedTypeSymbol type,
        IMethodSymbol constructor,
        Compilation compilation)
    {
        var attribute = compilation.GetTypeByMetadataName(
            HttpMetadataNames.SetsRequiredMembersAttribute);
        if (constructor.GetAttributes()
            .Any(value => SymbolEqualityComparer.Default.Equals(value.AttributeClass, attribute)))
        {
            return false;
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current
                .GetMembers()
                .Any(member => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
            {
                return true;
            }
        }

        return false;
    }
}
