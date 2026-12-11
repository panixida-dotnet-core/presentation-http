using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Rename;

using PANiXiDA.Core.Presentation.Http.Shared.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private const string NameOfKeyword = "nameof";

    private static async Task<Solution?> RenameTypeAsync(Solution solution, Compilation compilation, INamedTypeSymbol type,
        string? target, CancellationToken cancellationToken)
    {
        if (target is not { Length: > 0 } || target == type.Name || !SyntaxFacts.IsValidIdentifier(target)
            || type.ContainingNamespace.GetMembers(target).Any()
            || !await PreservesTypeMetadataAsync(solution, compilation, type, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return await Renamer.RenameSymbolAsync(solution, type, new SymbolRenameOptions(), target, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> PreservesTypeMetadataAsync(Solution solution, Compilation compilation, INamedTypeSymbol type,
        CancellationToken cancellationToken)
    {
        return HasStaticMetadata(type, compilation, cancellationToken)
            && !await UsesTypeNameAsync(solution, type, cancellationToken).ConfigureAwait(false);
    }

    private static bool HasStaticMetadata(INamedTypeSymbol type, Compilation compilation, CancellationToken cancellationToken)
    {
        var symbols = new HttpSymbols(compilation);
        if (HttpSymbols.Implements(type, symbols.Group))
        {
            return HasStaticStrings(type, symbols.Group, compilation, [HttpMemberNames.Name, HttpMemberNames.Route], cancellationToken)
                && HasStaticVersion(HttpSymbols.ContractProperty(type, symbols.Group, HttpMemberNames.ApiVersion), compilation, cancellationToken)
                && HasStableMappedMetadata(type, symbols.Group, symbols, cancellationToken);
        }

        return !HttpSymbols.Implements(type, symbols.Endpoint)
            || HasStaticStrings(type, symbols.Endpoint, compilation, [HttpMemberNames.Name, HttpMemberNames.Route, HttpMemberNames.Summary], cancellationToken)
                && HasStableMappedMetadata(type, symbols.Endpoint, symbols, cancellationToken);
    }

    private static bool HasStaticStrings(INamedTypeSymbol type, INamedTypeSymbol? contract, Compilation compilation,
        string[] names, CancellationToken cancellationToken)
    {
        return names.All(name => HttpMetadata.ConstantString(compilation,
            HttpSymbols.ContractProperty(type, contract, name), cancellationToken) is not null);
    }

    private static bool HasStaticVersion(IPropertySymbol? property, Compilation compilation, CancellationToken cancellationToken)
    {
        var expression = HttpMetadata.SourceExpression(property, cancellationToken);
        return expression is not null && compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, cancellationToken)
            is IObjectCreationOperation { Initializer: null } version && HttpSymbols.Same(version.Type, property!.Type)
            && version.Arguments.All(argument => HttpOperations.Unwrap(argument.Value)!.ConstantValue.HasValue);
    }

    private static async Task<bool> UsesTypeNameAsync(Solution solution, INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        var references = await SymbolFinder.FindReferencesAsync(type, solution, cancellationToken).ConfigureAwait(false);
        foreach (var location in references.SelectMany(group => group.Locations)
            .Where(reference => !reference.IsImplicit).Select(reference => reference.Location))
        {
            var root = await location.SourceTree!.GetRootAsync(cancellationToken).ConfigureAwait(false);
            var node = root.FindNode(location.SourceSpan, getInnermostNodeForTie: true);
            if (node.AncestorsAndSelf().Any(parent => parent is TypeOfExpressionSyntax
                    or InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: NameOfKeyword } }))
            {
                return true;
            }
        }

        return false;
    }
}
