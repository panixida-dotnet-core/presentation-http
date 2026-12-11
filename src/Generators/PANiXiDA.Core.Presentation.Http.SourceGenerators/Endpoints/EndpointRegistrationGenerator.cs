using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using System.Collections.Immutable;
using System.Text;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.SourceGenerators.Endpoints;

/// <summary>
/// Generates endpoint discovery results and constructor factories for the consuming assembly.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed partial class EndpointRegistrationGenerator : IIncrementalGenerator
{
    private const string HintName = "EndpointRegistrations" + HttpConventions.GeneratedFileSuffix;
    private const string NestedTypeSeparator = "+";

    /// <summary>
    /// Registers semantic discovery of concrete endpoint and group implementations.
    /// </summary>
    /// <param name="context">The generator initialization context.</param>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var types = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is TypeDeclarationSyntax { BaseList: not null },
                static (syntax, token) => syntax.SemanticModel.GetDeclaredSymbol(
                    syntax.Node,
                    token) as INamedTypeSymbol)
            .Where(static type => type is { TypeKind: TypeKind.Class or TypeKind.Struct, IsAbstract: false })
            .Collect();

        context.RegisterSourceOutput(
            types.Combine(context.CompilationProvider),
            static (output, input) => Generate(output, input.Left, input.Right));
    }

    private static void Generate(
        SourceProductionContext context,
        ImmutableArray<INamedTypeSymbol?> candidates,
        Compilation compilation)
    {
        var registry = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointRegistry);
        var groupContract = compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointGroup);
        var endpointContract = compilation.GetTypeByMetadataName(HttpMetadataNames.GenericEndpoint);
        if (registry is null || groupContract is null || endpointContract is null)
        {
            return;
        }

        var groups = new List<INamedTypeSymbol>();
        var endpoints = new Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>(SymbolEqualityComparer.Default);
        var factories = new Dictionary<INamedTypeSymbol, string>(SymbolEqualityComparer.Default);
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var candidate in candidates.OrderBy(type => GetRuntimeName(type!), StringComparer.Ordinal))
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var type = candidate!;
            if (!seen.Add(type))
            {
                continue;
            }

            var isGroup = type.AllInterfaces.Any(item => SymbolEqualityComparer.Default.Equals(item, groupContract));
            var contracts = type.AllInterfaces
                .Where(item => SymbolEqualityComparer.Default.Equals(item.OriginalDefinition, endpointContract))
                .ToArray();
            if (!isGroup && contracts.Length == 0)
            {
                continue;
            }

            if (!IsSupportedType(type, compilation))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    UnsupportedType,
                    type.Locations[0],
                    type.ToDisplayString()));
                continue;
            }

            var factory = ConstructorFactoryBuilder.Build(
                context,
                compilation,
                type,
                AmbiguousConstructor,
                UnsupportedConstructor);
            if (factory is null)
            {
                continue;
            }

            factories.Add(type, factory);
            if (isGroup)
            {
                groups.Add(type);
            }

            AddEndpoints(context, compilation, type, contracts, endpoints);
        }

        context.AddSource(
            HintName,
            SourceText.From(BuildSource(groups, endpoints, factories), Encoding.UTF8));
    }

    private static void AddEndpoints(
        SourceProductionContext context,
        Compilation compilation,
        INamedTypeSymbol type,
        INamedTypeSymbol[] contracts,
        Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> endpoints)
    {
        foreach (var contract in contracts)
        {
            var group = (INamedTypeSymbol)contract.TypeArguments[0];
            if (!SymbolEqualityComparer.Default.Equals(group.ContainingAssembly, compilation.Assembly))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    ExternalGroup,
                    type.Locations[0],
                    type.ToDisplayString(),
                    group.ToDisplayString()));
                continue;
            }

            if (!endpoints.TryGetValue(group, out var groupEndpoints))
            {
                groupEndpoints = [];
                endpoints.Add(group, groupEndpoints);
            }

            groupEndpoints.Add(type);
        }
    }

    private static bool IsSupportedType(
        INamedTypeSymbol type,
        Compilation compilation)
    {
        if (type.IsRefLikeType)
        {
            return false;
        }

        for (var current = type; current is not null; current = current.ContainingType)
        {
            if (current.Arity > 0 || current.IsFileLocal)
            {
                return false;
            }
        }

        return compilation.IsSymbolAccessibleWithin(type, compilation.Assembly);
    }

    private static string GetRuntimeName(INamedTypeSymbol type)
    {
        if (type.ContainingType is not null)
        {
            return GetRuntimeName(type.ContainingType) + NestedTypeSeparator + type.MetadataName;
        }

        return type.ContainingNamespace.IsGlobalNamespace
            ? type.MetadataName
            : type.ContainingNamespace.ToDisplayString() + HttpMetadataNames.NamespaceSeparator + type.MetadataName;
    }
}
