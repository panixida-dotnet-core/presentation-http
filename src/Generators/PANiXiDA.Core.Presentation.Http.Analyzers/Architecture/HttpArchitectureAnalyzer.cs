using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Pagination;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

/// <summary>
/// Checks HTTP endpoint architecture conventions.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class HttpArchitectureAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => HttpRules.Architecture;

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(start =>
        {
            var symbols = new HttpSymbols(start.Compilation);
            var services = new HttpHandlerServices(symbols, start.CancellationToken);
            var options = start.Options.AnalyzerConfigOptionsProvider;
            var projectDirectory = options.GlobalOptions.TryGetValue(HttpConventions.ProjectDirectoryOption, out var directory) ? directory : null;
            var conventions = new HttpConventions(start.Compilation.AssemblyName, projectDirectory);
            var sources = new HttpSliceSources(conventions, options, start.CancellationToken);
            var registrations = new HttpRegistrations(symbols, start.CancellationToken);
            HttpPagination? pagination = null;
            if (symbols.MapBuilder is not null && symbols.PageParameters is not null && symbols.PageResult is not null)
            {
                pagination = new HttpPagination(symbols, registrations, start.CancellationToken);
                start.RegisterOperationBlockAction(pagination.AnalyzeBlock);
                start.RegisterCompilationEndAction(pagination.Report);
            }

            start.RegisterSymbolStartAction(symbol => RegisterEndpoint(symbol, symbols, services, conventions, sources, registrations, pagination),
                SymbolKind.NamedType);
        });
    }

    private static void RegisterEndpoint(SymbolStartAnalysisContext context, HttpSymbols symbols, HttpHandlerServices services, HttpConventions conventions,
        HttpSliceSources sources, HttpRegistrations registrations, HttpPagination? pagination)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!HttpSymbols.IsConcrete(type) || !HttpSymbols.Implements(type, symbols.Endpoint))
        {
            return;
        }

        var components = new SliceComponents();
        var authoredDeclarations = new HashSet<Location>();
        context.RegisterSyntaxNodeAction(node =>
        {
            var declaration = (TypeDeclarationSyntax)node.Node;
            lock (components)
            {
                if (!node.IsGeneratedCode && !conventions.IsVirtualSource(node.Node.SyntaxTree.FilePath))
                {
                    authoredDeclarations.Add(declaration.Identifier.GetLocation());
                }

                AddReferencedParts(node, symbols, registrations, type, components);
            }
        }, SyntaxKind.ClassDeclaration, SyntaxKind.RecordDeclaration, SyntaxKind.StructDeclaration, SyntaxKind.RecordStructDeclaration);
        context.RegisterSymbolEndAction(end =>
        {
            var authored = type.Locations.Where(authoredDeclarations.Contains).ToArray();
            var group = symbols.EndpointGroup(type);
            AnalyzeEndpointLayout(end, conventions, type, group, authored);
            AnalyzeRegistrations(end, symbols, services, type, group, registrations, components);
            pagination?.AnalyzeEndpoint(type);
            ReportContractDiagnostics(end, type, sources, authored, components);
        });
    }

    private static void ReportTarget(SymbolAnalysisContext context, DiagnosticDescriptor rule, Location location, string target, params object[] arguments)
    {
        context.ReportDiagnostic(Diagnostic.Create(rule, location,
            ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.Target, target), arguments));
    }
}
