using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

/// <summary>
/// Checks opt-in HTTP endpoint architecture conventions.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class HttpArchitectureAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => HttpRules.All;

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            var symbols = new HttpSymbols(start.Compilation);
            var services = new HttpHandlerServices(symbols, start.CancellationToken);
            start.RegisterSymbolAction(symbolContext => AnalyzeType(symbolContext, symbols, services), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, HttpSymbols symbols, HttpHandlerServices services)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.Locations.FirstOrDefault(location => HttpConventions.For(context.Options.AnalyzerConfigOptionsProvider,
            location.SourceTree!, context.Compilation).Enabled) is not { } location)
        {
            return;
        }

        var conventions = HttpConventions.For(context.Options.AnalyzerConfigOptionsProvider, location.SourceTree!, context.Compilation);
        if (symbols.IsMapper(type) && !type.Name.EndsWith(HttpConventions.MapperSuffix, StringComparison.Ordinal))
        {
            ReportTarget(context, HttpRules.MapperSuffix, location, type.Name + HttpConventions.MapperSuffix, type.Name);
        }

        if (!HttpSymbols.IsConcrete(type))
        {
            return;
        }

        var group = HttpSymbols.Implements(type, symbols.Group);
        var endpoint = HttpSymbols.Implements(type, symbols.Endpoint);
        if (!group && !endpoint)
        {
            return;
        }

        if (type.TypeKind == TypeKind.Class && !type.IsSealed)
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.Sealed, location, type.Name));
        }

        if (group)
        {
            AnalyzeGroup(context, symbols, conventions, type, location);
        }

        if (endpoint)
        {
            AnalyzeEndpoint(context, symbols, conventions, services, type, location);
        }
    }

    private static void ReportTarget(SymbolAnalysisContext context, DiagnosticDescriptor rule, Location location, string target, params object[] arguments)
    {
        context.ReportDiagnostic(Diagnostic.Create(rule, location,
            ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.Target, target), arguments));
    }
}
