using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static void AddDeclaredInputs(HttpHandlerServices services, INamedTypeSymbol endpoint, HashSet<INamedTypeSymbol> inputs)
    {
        var methods = endpoint.GetMembers().OfType<IMethodSymbol>().Where(method =>
            !method.IsImplicitlyDeclared && method.MethodKind is not (MethodKind.Constructor or MethodKind.StaticConstructor));
        foreach (var parameter in methods.SelectMany(method => method.Parameters))
        {
            var type = parameter.Type is IArrayTypeSymbol array ? array.ElementType : parameter.Type;
            if (type is INamedTypeSymbol named && HttpSymbols.Same(named.ContainingNamespace, endpoint.ContainingNamespace)
                && HttpSymbols.Same(named.ContainingAssembly, endpoint.ContainingAssembly) && !services.IsService(parameter))
            {
                inputs.Add(named.OriginalDefinition);
            }
        }
    }

    private static void AddMetadataContracts(HttpRegistrations registrations, IInvocationOperation call, INamedTypeSymbol endpoint,
        SliceComponents components)
    {
        var explicitlyGeneric = !call.TargetMethod.TypeArguments.IsEmpty;
        if (registrations.IsMetadata(call, HttpMemberNames.Accepts))
        {
            AddContracts(HttpRouteMetadata.ContractTypes(call, HttpRouteMetadata.RequestTypeArgument), components.Inputs, endpoint, explicitlyGeneric);
        }
        else if (registrations.IsMetadata(call, HttpMemberNames.Produces))
        {
            AddContracts(HttpRouteMetadata.ContractTypes(call, HttpMemberNames.ResponseTypeParameter), components.Outputs, endpoint, explicitlyGeneric);
        }
    }

    private static void ReportContractDiagnostics(SymbolAnalysisContext context, INamedTypeSymbol endpoint, HttpSliceSources sources,
        Location[] authored, SliceComponents components)
    {
        AnalyzeSuffixes(context, components.Inputs, HttpRules.RequestSuffix, HttpConventions.RequestSuffix, sources);
        AnalyzeSuffixes(context, components.Outputs, HttpRules.ResponseSuffix, HttpConventions.ResponseSuffix, sources);
        var folders = authored.Select(part => HttpConventions.Directory(part.SourceTree!.FilePath)).ToArray();
        foreach (var component in components.Inputs.Concat(components.Outputs).Concat(components.Mappers)
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
        {
            AnalyzeColocation(context, endpoint, component, sources, folders);
        }
    }

    private static void AddContracts(IEnumerable<ITypeSymbol> types, HashSet<INamedTypeSymbol> contracts, INamedTypeSymbol endpoint,
        bool explicitlyGeneric = false)
    {
        foreach (var type in types)
        {
            if (type is IArrayTypeSymbol array)
            {
                AddContracts([array.ElementType], contracts, endpoint, explicitlyGeneric);
            }

            if (type is not INamedTypeSymbol named)
            {
                continue;
            }

            if (HttpSymbols.Same(named.ContainingAssembly, endpoint.ContainingAssembly)
                && (explicitlyGeneric || named.TypeKind is TypeKind.Class or TypeKind.Struct)
                && named.Locations.Any(location => location.IsInSource))
            {
                contracts.Add(named.OriginalDefinition);
            }

            AddContracts(named.TypeArguments, contracts, endpoint, explicitlyGeneric);
        }
    }

    private static void AnalyzeSuffixes(SymbolAnalysisContext context, IEnumerable<INamedTypeSymbol> types,
        DiagnosticDescriptor rule, string suffix, HttpSliceSources sources)
    {
        foreach (var type in types.Where(type => !type.MetadataName.EndsWith(suffix, StringComparison.Ordinal)))
        {
            var location = sources.AuthoredLocations(type).FirstOrDefault() ?? type.Locations[0];
            context.ReportDiagnostic(Diagnostic.Create(rule, location, type.MetadataName));
        }
    }

    private static void AnalyzeColocation(SymbolAnalysisContext context, INamedTypeSymbol endpoint, INamedTypeSymbol component,
        HttpSliceSources sources, string[] folders)
    {
        var sameNamespace = HttpSymbols.Same(endpoint.ContainingNamespace, component.ContainingNamespace);
        var parts = sources.AuthoredLocations(component).ToArray();
        if (parts.Length == 0 && !sameNamespace)
        {
            ReportTarget(context, HttpRules.Colocation, component.Locations[0], string.Empty, component.Name, endpoint.Name);
        }

        foreach (var location in parts)
        {
            var sharesFolder = folders.Contains(HttpConventions.Directory(location.SourceTree!.FilePath), StringComparer.OrdinalIgnoreCase);
            if (!sameNamespace || folders.Length > 0 && !sharesFolder)
            {
                var target = sharesFolder ? endpoint.ContainingNamespace.ToDisplayString() : string.Empty;
                ReportTarget(context, HttpRules.Colocation, location, target, component.Name, endpoint.Name);
            }
        }
    }
}
