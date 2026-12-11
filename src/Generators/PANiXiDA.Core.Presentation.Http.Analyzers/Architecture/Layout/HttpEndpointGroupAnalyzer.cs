using System.Collections.Concurrent;
using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Layout;

/// <summary>
/// Checks the feature layout and names of HTTP endpoint groups.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class HttpEndpointGroupAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [HttpRules.GroupLayout, HttpRules.GroupTypeName, HttpRules.GroupName];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(static start =>
        {
            var group = start.Compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointGroup);
            var options = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            var projectDirectory = options.TryGetValue(HttpConventions.ProjectDirectoryOption, out var directory) ? directory : null;
            var conventions = new HttpConventions(start.Compilation.AssemblyName, projectDirectory);
            start.RegisterSymbolStartAction(symbol => RegisterGroup(symbol, group, conventions), SymbolKind.NamedType);
        });
    }

    private static void RegisterGroup(SymbolStartAnalysisContext context, INamedTypeSymbol? group, HttpConventions conventions)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!HttpSymbols.IsConcrete(type) || !HttpSymbols.Implements(type, group))
        {
            return;
        }

        var authored = new ConcurrentDictionary<Location, string>();
        context.RegisterSyntaxNodeAction(node =>
        {
            var declaration = (TypeDeclarationSyntax)node.Node;
            if (!node.IsGeneratedCode && !IsVirtualSource(declaration.SyntaxTree.FilePath, conventions)
                && HttpSymbols.Same(node.SemanticModel.GetDeclaredSymbol(declaration, node.CancellationToken), type))
            {
                authored.TryAdd(declaration.Identifier.GetLocation(), declaration.SyntaxTree.FilePath);
            }
        }, SyntaxKind.ClassDeclaration, SyntaxKind.RecordDeclaration, SyntaxKind.StructDeclaration, SyntaxKind.RecordStructDeclaration);
        context.RegisterSymbolEndAction(end => AnalyzeGroup(end, type, group, conventions, authored));
    }

    private static void AnalyzeGroup(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol? contract,
        HttpConventions conventions, ConcurrentDictionary<Location, string> authored)
    {
        var location = type.Locations.FirstOrDefault(authored.ContainsKey) ?? type.Locations[0];
        var feature = conventions.GroupFeature(type.ContainingNamespace);
        AnalyzeGroupLayout(context, type, conventions, authored, location, feature);

        if (feature is null)
        {
            return;
        }

        var expected = feature + HttpConventions.GroupSuffix;
        if (!string.Equals(type.MetadataName, expected, StringComparison.Ordinal))
        {
            var target = type.Arity == 0 && !type.IsFileLocal && authored.Count == type.DeclaringSyntaxReferences.Length
                ? expected : string.Empty;
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupTypeName, location, Target(target), type.MetadataName, expected));
        }

        AnalyzeGroupName(context, type, contract, location, feature);
    }

    private static ImmutableDictionary<string, string?> Target(string target) =>
        ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.Target, target);
}
