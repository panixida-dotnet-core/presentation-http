using System.Globalization;

using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Metadata;

internal static class HttpPublicProperties
{
    private static readonly SymbolDisplayFormat s_signatureFormat = SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
        SymbolDisplayMiscellaneousOptions.ExpandNullable | SymbolDisplayMiscellaneousOptions.ExpandValueTuple);

    internal static IPropertySymbol? Find(INamedTypeSymbol type, string name)
    {
        var properties = new List<IPropertySymbol>();
        var overrides = new List<IPropertySymbol>();
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        for (var declaring = type; declaring is not null; declaring = declaring.BaseType)
        {
            foreach (var property in declaring.GetMembers().OfType<IPropertySymbol>().Where(property => property.MetadataName == name && !property.IsStatic))
            {
                if ((!HttpSymbols.Same(declaring, type) && property.DeclaredAccessibility == Accessibility.Private)
                    || overrides.Any(derived => OverridesSlot(derived, property)))
                {
                    continue;
                }

                if (property.OverriddenProperty is not null)
                {
                    overrides.Add(property);
                }

                if (signatures.Add(PropertySignature(property)))
                {
                    properties.Add(property);
                }
            }
        }

        return HttpSymbols.SingleOrDefaultIfUnique(properties.Where(property => property.DeclaredAccessibility == Accessibility.Public));
    }

    internal static bool IsGetOnly(INamedTypeSymbol type, IPropertySymbol? property) =>
        property?.GetMethod is not null && (property.SetMethod is null
            || property.SetMethod.DeclaredAccessibility == Accessibility.Private && !HttpSymbols.Same(property.ContainingType, type));

    private static bool OverridesSlot(IPropertySymbol derived, IPropertySymbol inherited)
    {
        for (var current = derived; current.OverriddenProperty is { } overridden && Signature(current.Type) == Signature(overridden.Type);
            current = overridden)
        {
            if (HttpSymbols.Same(overridden, inherited))
            {
                return true;
            }
        }

        return false;
    }

    private static string PropertySignature(IPropertySymbol property)
    {
        var definition = property.OriginalDefinition;
        var parameters = string.Join(";", definition.Parameters.Select(parameter => $"{parameter.RefKind}:{Signature(parameter.Type)}"));
        return $"{definition.RefKind}:{Signature(definition.Type)}({parameters})";
    }

    private static string Signature(ITypeSymbol type) => string.Concat(type.ToDisplayParts(s_signatureFormat).Select(part => part.Symbol switch
    {
        ITypeParameterSymbol parameter => "`" + MetadataOrdinal(parameter).ToString(CultureInfo.InvariantCulture),
        IDynamicTypeSymbol => "global::System.Object",
        _ => part.ToString()
    }));

    private static int MetadataOrdinal(ITypeParameterSymbol parameter)
    {
        var ordinal = parameter.Ordinal;
        for (var container = parameter.ContainingType!.ContainingType; container is not null; container = container.ContainingType)
        {
            ordinal += container.Arity;
        }

        return ordinal;
    }
}
