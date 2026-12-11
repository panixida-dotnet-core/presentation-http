using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzer
{
    private static void AnalyzeMapper(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol? mapperAttribute)
    {
        if (type.MetadataName.EndsWith(HttpConventions.MapperSuffix, StringComparison.Ordinal)
            || !type.GetAttributes().Any(attribute => HttpSymbols.Same(attribute.AttributeClass, mapperAttribute)))
        {
            return;
        }

        ImmutableDictionary<string, string?> properties = context.IsGeneratedCode ? s_generatedProperties : [];
        if (!context.IsGeneratedCode && type.Arity == 0)
        {
            properties = properties.Add(HttpDiagnosticProperties.Target, type.Name + HttpConventions.MapperSuffix);
        }

        context.ReportDiagnostic(Diagnostic.Create(HttpRules.MapperSuffix, DeclarationLocation(type), properties, type.MetadataName));
    }
}
