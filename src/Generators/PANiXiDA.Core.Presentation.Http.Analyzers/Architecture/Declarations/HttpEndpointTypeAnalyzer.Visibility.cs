using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzer
{
    private const string PresentationAssemblySuffix = ".Presentation";

    private static void AnalyzeFeatureVisibility(SymbolAnalysisContext context, INamedTypeSymbol type)
    {
        if (type.DeclaredAccessibility == Accessibility.Internal || type.IsImplicitlyDeclared
            || !type.ContainingAssembly.Name.EndsWith(PresentationAssemblySuffix, StringComparison.Ordinal)
            || !HasFeatureSuffix(type.Name) || !IsFeatureNamespace(type.ContainingNamespace))
        {
            return;
        }

        var generated = context.Compilation.GetTypeByMetadataName(HttpMetadataNames.CompilerGeneratedAttribute);
        if (!type.GetAttributes().Any(attribute => HttpSymbols.Same(attribute.AttributeClass, generated)))
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.FeatureVisibility, DeclarationLocation(type), type.Name));
        }
    }

    private static bool HasFeatureSuffix(string name) =>
        name.EndsWith(HttpConventions.EndpointSuffix, StringComparison.Ordinal)
        || name.EndsWith(HttpConventions.RequestSuffix, StringComparison.Ordinal)
        || name.EndsWith(HttpConventions.ResponseSuffix, StringComparison.Ordinal)
        || name.EndsWith(HttpConventions.MapperSuffix, StringComparison.Ordinal);

    private static bool IsFeatureNamespace(INamespaceSymbol ns)
    {
        for (var current = ns; !current.IsGlobalNamespace; current = current.ContainingNamespace)
        {
            if (current.Name == HttpConventions.FeaturesFolder)
            {
                return true;
            }
        }

        return false;
    }
}
