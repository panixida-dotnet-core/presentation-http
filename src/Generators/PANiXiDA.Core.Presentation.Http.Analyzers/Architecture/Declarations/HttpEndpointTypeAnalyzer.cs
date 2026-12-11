using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

/// <summary>
/// Checks the names and sealing of HTTP classes, including generated types.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HttpEndpointTypeAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableDictionary<string, string?> s_generatedProperties =
        ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.GeneratedDeclaration, null);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [HttpRules.EndpointSuffix, HttpRules.Sealed];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            var endpointContract = start.Compilation.GetTypeByMetadataName(HttpMetadataNames.Endpoint);
            var groupContract = start.Compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointGroup);
            start.RegisterSymbolAction(symbolContext => AnalyzeType(symbolContext, endpointContract, groupContract), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, INamedTypeSymbol? endpointContract, INamedTypeSymbol? groupContract)
    {
        if (context.Symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false } type)
        {
            return;
        }

        var endpoint = HttpSymbols.Implements(type, endpointContract);
        if (!endpoint && !HttpSymbols.Implements(type, groupContract))
        {
            return;
        }

        var location = type.Locations.FirstOrDefault(part => !HttpConventions.IsGeneratedPath(part.SourceTree!.FilePath))
            ?? type.Locations[0];
        var properties = context.IsGeneratedCode ? s_generatedProperties : ImmutableDictionary<string, string?>.Empty;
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
}
