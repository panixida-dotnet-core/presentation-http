using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Rename;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private static async Task<Solution?> EditTypeAsync(Document document, SemanticModel model, SyntaxNode node, string id,
        string? target, CancellationToken cancellationToken)
    {
        if (node.FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { } declaration
            || model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol type || !IsInternal(type, document.Project.Solution))
        {
            return null;
        }

        switch (id)
        {
            case HttpDiagnosticIds.Sealed:
                if (type.IsSealed || type.IsAbstract || type.GetMembers().Any(member => !member.IsImplicitlyDeclared
                    && (member.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedOrInternal or Accessibility.ProtectedAndInternal
                        || !member.IsOverride && member.IsVirtual))
                    || (await SymbolFinder.FindDerivedClassesAsync(type, document.Project.Solution, cancellationToken: cancellationToken)
                        .ConfigureAwait(false)).Any())
                {
                    return null;
                }

                var index = declaration.Modifiers.IndexOf(SyntaxKind.PartialKeyword);
                return Replace(document, declaration, declaration.WithModifiers(declaration.Modifiers.Insert(
                    index < 0 ? declaration.Modifiers.Count : index, SyntaxFactory.Token(SyntaxKind.SealedKeyword))), cancellationToken);

            case HttpDiagnosticIds.GroupTypeName:
            case HttpDiagnosticIds.EndpointSuffix:
            case HttpDiagnosticIds.MapperSuffix:
                return await RenameTypeAsync(document.Project.Solution, model.Compilation, type, target, cancellationToken)
                    .ConfigureAwait(false);

            case HttpDiagnosticIds.GroupLayout:
            case HttpDiagnosticIds.EndpointLayout:
            case HttpDiagnosticIds.Colocation:
                if (string.IsNullOrEmpty(target)
                    || !await PreservesTypeMetadataAsync(document.Project.Solution, model.Compilation, type, cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                return await MatchNamespaceAsync(document, declaration, type, target, cancellationToken).ConfigureAwait(false);

            default:
                return null;
        }
    }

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
            return HasStaticStrings(type, symbols.Group, compilation, ["Name", "Route"], cancellationToken)
                && HasStaticVersion(HttpSymbols.ContractProperty(type, symbols.Group, "ApiVersion"), compilation, cancellationToken);
        }

        return !HttpSymbols.Implements(type, symbols.Endpoint)
            || HasStaticStrings(type, symbols.Endpoint, compilation, ["Name", "Route", "Summary"], cancellationToken);
    }

    private static bool HasStaticStrings(INamedTypeSymbol type, INamedTypeSymbol? contract, Compilation compilation,
        string[] names, CancellationToken cancellationToken)
    {
        return names.All(name => HttpMetadata.TryGetString(compilation,
            HttpSymbols.ContractProperty(type, contract, name), cancellationToken, out _, out _));
    }

    private static bool HasStaticVersion(IPropertySymbol? property, Compilation compilation, CancellationToken cancellationToken)
    {
        var expression = HttpMetadata.SourceExpression(property, cancellationToken);
        return expression is not null && compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, cancellationToken)
            is IObjectCreationOperation { Initializer: null } version && HttpSymbols.Same(version.Type, property?.Type)
            && version.Arguments.All(argument => HttpOperations.Unwrap(argument.Value)?.ConstantValue.HasValue == true);
    }

    private static async Task<bool> UsesTypeNameAsync(Solution solution, INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        var references = await SymbolFinder.FindReferencesAsync(type, solution, cancellationToken).ConfigureAwait(false);
        foreach (var reference in references.SelectMany(group => group.Locations).Where(location => !location.IsImplicit))
        {
            var root = await reference.Document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var node = root?.FindNode(reference.Location.SourceSpan, getInnermostNodeForTie: true);
            if (node?.AncestorsAndSelf().Any(parent => parent is TypeOfExpressionSyntax
                or InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } }) == true)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<Solution?> GetOnlyAsync(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        if (node.FirstAncestorOrSelf<PropertyDeclarationSyntax>() is not { AccessorList: { } accessors } property
            || model.GetDeclaredSymbol(property, cancellationToken) is not IPropertySymbol symbol
            || symbol.GetMethod?.DeclaredAccessibility != Accessibility.Public || symbol.SetMethod?.DeclaredAccessibility != Accessibility.Private
            || symbol.IsVirtual || symbol.IsOverride || symbol.IsRequired
            || accessors.Accessors.FirstOrDefault(accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration)
                || accessor.IsKind(SyntaxKind.InitAccessorDeclaration)) is not { Body: null, ExpressionBody: null } setter
            || HasSignificantTrivia(setter))
        {
            return null;
        }

        var references = await SymbolFinder.FindReferencesAsync(symbol, document.Project.Solution, cancellationToken).ConfigureAwait(false);
        foreach (var reference in references.SelectMany(group => group.Locations))
        {
            var root = await reference.Document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var syntax = root?.FindNode(reference.Location.SourceSpan, getInnermostNodeForTie: true);
            if (syntax is null || syntax.Ancestors().Any(parent => parent is AssignmentExpressionSyntax assignment
                    && assignment.Left.Span.Contains(syntax.Span) || parent is PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax))
            {
                return null;
            }
        }

        return Replace(document, property, property.WithAccessorList(accessors.WithAccessors(accessors.Accessors.Remove(setter))), cancellationToken);
    }
}
