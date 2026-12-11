using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Layout;

public sealed partial class HttpEndpointGroupAnalyzer
{
    private static void AnalyzeGroupName(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol? contract,
        Location location, string feature)
    {
        var publicName = HttpPublicProperties.Find(type, HttpMemberNames.Name);
        var contractName = DispatchProperty(type, HttpSymbols.ContractProperty(type, contract, HttpMemberNames.Name));
        if (!type.GetMembers(HttpMemberNames.Name).OfType<IPropertySymbol>().Any(property =>
                property is { IsStatic: true, DeclaredAccessibility: Accessibility.Public })
            && HttpGroupName.MatchesFeature(context.Compilation, publicName, feature, context.CancellationToken)
            && HttpGroupName.MatchesFeature(context.Compilation, contractName, feature, context.CancellationToken))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupName, location, type.Name, feature));
    }

    private static IPropertySymbol? DispatchProperty(INamedTypeSymbol type, IPropertySymbol? property)
    {
        if (property is null)
        {
            return null;
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            var implementation = current.GetMembers(property.Name).OfType<IPropertySymbol>()
                .FirstOrDefault(candidate => Overrides(candidate, property));
            if (implementation is not null)
            {
                return implementation;
            }
        }

        return property;
    }

    private static bool Overrides(IPropertySymbol candidate, IPropertySymbol expected)
    {
        for (var current = candidate.OverriddenProperty; current is not null; current = current.OverriddenProperty)
        {
            if (HttpSymbols.Same(current, expected))
            {
                return true;
            }
        }

        return false;
    }
}
