using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static void AddReferencedParts(SyntaxNodeAnalysisContext context, HttpSymbols symbols, HttpRegistrations registrations,
        INamedTypeSymbol endpoint, SliceComponents components)
    {
        var declaration = context.Node;
        var model = context.SemanticModel;
        foreach (var syntax in declaration.DescendantNodes(node => node == declaration || node is not BaseTypeDeclarationSyntax))
        {
            switch (syntax)
            {
                case InvocationExpressionSyntax invocation when IsMetadataInvocation(invocation.Expression)
                    && model.GetOperation(invocation, context.CancellationToken) is IInvocationOperation call:
                    AddMetadataContracts(registrations, call, endpoint, components);
                    break;
                case SimpleNameSyntax name:
                    var owner = MapperOwner(model.GetSymbolInfo(name, context.CancellationToken).Symbol);
                    AddMapper(symbols, endpoint, owner, components.Mappers);
                    break;
            }
        }
    }

    private static bool IsMetadataInvocation(ExpressionSyntax expression)
    {
        var name = expression switch
        {
            MemberAccessExpressionSyntax member => member.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            SimpleNameSyntax simple => simple,
            _ => null
        };
        return name?.Identifier.ValueText is HttpMemberNames.Accepts or HttpMemberNames.Produces;
    }

    private static INamedTypeSymbol? MapperOwner(ISymbol? symbol) => symbol switch
    {
        INamedTypeSymbol type => type,
        IMethodSymbol method => (method.ReducedFrom ?? method).ContainingType,
        _ => null
    };

    private static void AddMapper(HttpSymbols symbols, INamedTypeSymbol endpoint, INamedTypeSymbol? type, HashSet<INamedTypeSymbol> mappers)
    {
        if (type is not null && HttpSymbols.Same(type.ContainingAssembly, endpoint.ContainingAssembly)
            && (symbols.IsMapper(type) || type.Name.EndsWith(HttpConventions.MapperSuffix, StringComparison.Ordinal)))
        {
            mappers.Add(type.OriginalDefinition);
        }
    }

    private sealed class SliceComponents
    {
        internal HashSet<INamedTypeSymbol> Inputs { get; } = new(SymbolEqualityComparer.Default);
        internal HashSet<INamedTypeSymbol> Outputs { get; } = new(SymbolEqualityComparer.Default);
        internal HashSet<INamedTypeSymbol> Mappers { get; } = new(SymbolEqualityComparer.Default);
    }
}
