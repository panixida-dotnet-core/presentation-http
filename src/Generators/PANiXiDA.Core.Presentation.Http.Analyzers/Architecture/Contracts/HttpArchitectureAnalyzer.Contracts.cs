using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private const string RequestTypeArgument = "requestType";

    private static IEnumerable<ITypeSymbol> MetadataTypes(IInvocationOperation call)
    {
        foreach (var type in call.TargetMethod.TypeArguments)
        {
            yield return type;
        }

        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter?.Name is RequestTypeArgument or HttpMemberNames.ResponseTypeParameter
                && HttpOperations.Unwrap(argument.Value) is ITypeOfOperation typeOf)
            {
                yield return typeOf.TypeOperand;
            }
        }
    }

    private static void AddContracts(IEnumerable<ITypeSymbol> types, HashSet<INamedTypeSymbol> contracts, INamedTypeSymbol endpoint)
    {
        foreach (var type in types)
        {
            if (type is IArrayTypeSymbol array)
            {
                AddContracts([array.ElementType], contracts, endpoint);
            }

            if (type is not INamedTypeSymbol named)
            {
                continue;
            }

            if (HttpSymbols.Same(named.ContainingAssembly, endpoint.ContainingAssembly)
                && named.TypeKind is TypeKind.Class or TypeKind.Struct
                && named.Locations.Any(location => location.IsInSource))
            {
                contracts.Add(named.OriginalDefinition);
            }

            AddContracts(named.TypeArguments, contracts, endpoint);
        }
    }

    private static void AnalyzeSuffixes(SymbolAnalysisContext context, IEnumerable<INamedTypeSymbol> types,
        DiagnosticDescriptor rule, string suffix)
    {
        foreach (var type in types.Where(type => !type.Name.EndsWith(suffix, StringComparison.Ordinal)))
        {
            context.ReportDiagnostic(Diagnostic.Create(rule, type.Locations.First(location => location.IsInSource), type.Name));
        }
    }

    private static void AnalyzeColocation(SymbolAnalysisContext context, INamedTypeSymbol endpoint, INamedTypeSymbol component)
    {
        var folders = endpoint.DeclaringSyntaxReferences.Where(part => !IsGeneratedPath(part.SyntaxTree.FilePath))
            .Select(part => HttpConventions.Directory(part.SyntaxTree.FilePath)).ToArray();
        var sameNamespace = HttpSymbols.Same(endpoint.ContainingNamespace, component.ContainingNamespace);
        var parts = component.DeclaringSyntaxReferences.Where(part => !IsGeneratedPath(part.SyntaxTree.FilePath)).ToArray();
        foreach (var part in parts)
        {
            var sharesFolder = folders.Contains(HttpConventions.Directory(part.SyntaxTree.FilePath), StringComparer.OrdinalIgnoreCase);
            if (!sharesFolder || !sameNamespace)
            {
                var target = sharesFolder ? endpoint.ContainingNamespace.ToDisplayString() : string.Empty;
                var syntax = part.GetSyntax(context.CancellationToken);
                var location = syntax is BaseTypeDeclarationSyntax declaration ? declaration.Identifier.GetLocation() : syntax.GetLocation();
                ReportTarget(context, HttpRules.Colocation, location, target, component.Name, endpoint.Name);
            }
        }
    }
}
