using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IOperation? StableTaskCollection(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration || declaration.Variable.Initializer is not { Value: var initializer })
        {
            return null;
        }

        return OnlyReadsTaskCollection(declaration.Block, declaration.Model, local.Local, local, cancellationToken)
            ? declaration.Model.GetOperation(initializer, cancellationToken) : null;
    }

    private static bool IsStableTaskCollectionParameter(IParameterReferenceOperation reference, CancellationToken cancellationToken)
    {
        var model = reference.SemanticModel!;
        return OnlyReadsTaskCollection(model.SyntaxTree.GetRoot(cancellationToken), model, reference.Parameter, reference, cancellationToken);
    }

    private static bool OnlyReadsTaskCollection(SyntaxNode declaration, SemanticModel model, ISymbol symbol, IOperation consumed,
        CancellationToken cancellationToken) => declaration.DescendantNodes().OfType<IdentifierNameSyntax>()
        .Where(identifier => identifier.Identifier.ValueText == symbol.Name)
        .Select(identifier => model.GetOperation(identifier, cancellationToken)).OfType<IOperation>()
        .Where(reference => HttpSymbols.Same(TaskCollectionReference(reference), symbol))
        .All(reference => SameSyntax(reference, consumed) || IsTaskJoinArgument(reference, model.Compilation));

    private static ISymbol? TaskCollectionReference(IOperation reference) => reference switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        _ => null
    };

    private static bool IsTaskJoinArgument(IOperation reference, Compilation compilation)
    {
        var parent = reference.Parent;
        while (parent is IConversionOperation { OperatorMethod: null } or ISpreadOperation or ICollectionExpressionOperation)
        {
            parent = parent.Parent;
        }

        return parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation call } && IsTaskAggregate(call, compilation);
    }
}
