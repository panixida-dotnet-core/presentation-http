using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Behavior;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Declarations;

/// <summary>
/// Checks declarations of HTTP endpoints, groups, requests, responses and mappers, including generated types.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class HttpEndpointTypeAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableDictionary<string, string?> s_generatedProperties =
        ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.GeneratedDeclaration, null);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [HttpRules.GroupProperty, HttpRules.EndpointSuffix, HttpRules.Sealed, HttpRules.MapperSuffix,
            HttpRules.MetadataFormat, HttpRules.CreatedRoute, HttpRules.MediatorMapping, HttpRules.FeatureVisibility];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            var endpointContract = start.Compilation.GetTypeByMetadataName(HttpMetadataNames.Endpoint);
            var groupContract = start.Compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointGroup);
            HttpCreatedRouteAnalyzer.Register(start, endpointContract);
            HttpMediatorAnalyzer.Register(start, endpointContract);
            var mapperAttribute = start.Compilation.GetTypeByMetadataName(HttpMetadataNames.MapperAttribute);
            start.RegisterSymbolAction(symbolContext => AnalyzeType(symbolContext, endpointContract, groupContract, mapperAttribute), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, INamedTypeSymbol? endpointContract,
        INamedTypeSymbol? groupContract, INamedTypeSymbol? mapperAttribute)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        var isClass = type.TypeKind == TypeKind.Class;
        if (isClass)
        {
            AnalyzeMapper(context, type, mapperAttribute);
            AnalyzeFeatureVisibility(context, type);
        }

        if (!HttpSymbols.IsConcrete(type))
        {
            return;
        }

        var endpoint = HttpSymbols.Implements(type, endpointContract);
        var group = HttpSymbols.Implements(type, groupContract);
        if (!endpoint && !group)
        {
            return;
        }

        var location = DeclarationLocation(type);
        ImmutableDictionary<string, string?> properties = context.IsGeneratedCode ? s_generatedProperties : [];
        if (isClass)
        {
            AnalyzeShape(context, type, location, properties, endpoint);
        }

        if (group)
        {
            AnalyzeGroupProperties(context, type, location, properties);
        }

        AnalyzeMetadata(context, type, endpoint ? endpointContract : groupContract, location, includeSummary: endpoint);
    }

    private static void AnalyzeShape(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
        ImmutableDictionary<string, string?> properties, bool endpoint)
    {
        if (!type.IsSealed)
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.Sealed, location, properties, type.Name));
        }

        if (endpoint && !type.MetadataName.EndsWith(HttpConventions.EndpointSuffix, StringComparison.Ordinal))
        {
            var renameProperties = !context.IsGeneratedCode && type.Arity == 0
                ? properties.Add(HttpDiagnosticProperties.Target, type.Name + HttpConventions.EndpointSuffix)
                : properties;
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.EndpointSuffix, location, renameProperties, type.MetadataName));
        }
    }

    private static Location DeclarationLocation(INamedTypeSymbol type) =>
        type.Locations.FirstOrDefault(part => !HttpConventions.IsGeneratedPath(part.SourceTree!.FilePath)) ?? type.Locations[0];
}
