using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static IEnumerable<IOperation> InstanceInitializers(IMethodSymbol method, Compilation compilation, CancellationToken cancellationToken)
    {
        if (method.MethodKind != MethodKind.Constructor || method.DeclaringSyntaxReferences.Any(reference =>
            reference.GetSyntax(cancellationToken) is ConstructorDeclarationSyntax { Initializer.ThisOrBaseKeyword.RawKind: (int)SyntaxKind.ThisKeyword }))
        {
            return [];
        }

        return method.ContainingType.GetMembers().Where(member => !member.IsStatic)
            .SelectMany(member => member.DeclaringSyntaxReferences)
            .Select(reference => Initializer(reference.GetSyntax(cancellationToken))).OfType<EqualsValueClauseSyntax>()
            .Select(initializer => compilation.GetSemanticModel(initializer.SyntaxTree).GetOperation(initializer, cancellationToken))
            .OfType<IOperation>();
    }

    private static EqualsValueClauseSyntax? Initializer(SyntaxNode syntax) => syntax switch
    {
        VariableDeclaratorSyntax variable => variable.Initializer,
        PropertyDeclarationSyntax property => property.Initializer,
        _ => null
    };
}
