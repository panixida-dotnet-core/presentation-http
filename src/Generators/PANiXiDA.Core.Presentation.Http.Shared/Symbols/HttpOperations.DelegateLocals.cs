using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IOperation[]? DelegateLocalOperands(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        if (local.Local.Type.TypeKind != TypeKind.Delegate || LocalDeclaration(local, cancellationToken) is not { } declaration)
        {
            return null;
        }

        var (model, variable, statement, block) = declaration;
        var invocation = local.Syntax.Ancestors().OfType<StatementSyntax>()
            .First(candidate => candidate.Parent!.Span == block.Span);
        if (!HttpSymbols.Same(local.Local.ContainingSymbol, model.GetEnclosingSymbol(local.Syntax.SpanStart, cancellationToken))
            || !HasLinearAssignments(block, statement, invocation))
        {
            return null;
        }

        List<IOperation> operands =
        [
            .. variable.ChildNodes().OfType<EqualsValueClauseSyntax>()
                .Select(initializer => model.GetOperation(initializer.Value, cancellationToken)).OfType<IOperation>()
        ];
        foreach (var write in DelegateWrites(local, block, model, cancellationToken))
        {
            if (!HttpSymbols.Same(local.Local.ContainingSymbol, model.GetEnclosingSymbol(write.Syntax.SpanStart, cancellationToken))
                || !ApplyDelegateAssignment(write, block, invocation, operands))
            {
                return null;
            }
        }

        return [.. operands];
    }

    private static bool HasLinearAssignments(BlockSyntax block, StatementSyntax declaration, StatementSyntax invocation)
    {
        return !block.Statements.OfType<LabeledStatementSyntax>().Any()
            && block.Statements.Where(statement => statement.SpanStart > declaration.SpanStart && statement.SpanStart < invocation.SpanStart)
                .All(statement => statement is ExpressionStatementSyntax or LocalDeclarationStatementSyntax);
    }

    private static IEnumerable<ILocalReferenceOperation> DelegateWrites(ILocalReferenceOperation local, BlockSyntax block, SemanticModel model,
        CancellationToken cancellationToken)
    {
        return block.DescendantNodes().OfType<IdentifierNameSyntax>().Where(identifier => identifier.Identifier.ValueText == local.Local.Name)
            .Select(identifier => model.GetOperation(identifier, cancellationToken)).OfType<ILocalReferenceOperation>()
            .Where(reference => HttpSymbols.Same(reference.Local, local.Local) && IsWriteReference(reference, (IdentifierNameSyntax)reference.Syntax, block));
    }

    private static bool ApplyDelegateAssignment(ILocalReferenceOperation write, BlockSyntax block,
        StatementSyntax invocation, List<IOperation> operands)
    {
        if (write.Syntax.SpanStart >= invocation.Span.End)
        {
            return true;
        }

        if (write.Parent is not IAssignmentOperation assignment
            || assignment.Syntax.Parent is not ExpressionStatementSyntax statement
            || !block.Statements.Any(candidate => candidate.Span == statement.Span))
        {
            return false;
        }

        if (statement.Span == invocation.Span)
        {
            return true;
        }

        if (assignment is ISimpleAssignmentOperation)
        {
            operands.Clear();
        }
        else if (assignment is not ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null })
        {
            return false;
        }

        operands.Add(assignment.Value);
        return true;
    }
}
