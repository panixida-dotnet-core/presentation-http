using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static (IOperation Operation, TScope Scope)[]? DelegateLocalOperands<TScope>(ILocalReferenceOperation local, TScope scope,
        Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve, CancellationToken cancellationToken)
    {
        if (local.Local.Type.TypeKind != TypeKind.Delegate || LocalDeclaration(local, cancellationToken) is not { } declaration)
        {
            return null;
        }

        var (model, variable, statement, owner) = declaration;
        var block = (BlockSyntax)owner;
        var invocation = local.Syntax.Ancestors().OfType<StatementSyntax>()
            .First(candidate => candidate.Parent!.Span == block.Span);
        if (!HttpSymbols.Same(local.Local.ContainingSymbol, model.GetEnclosingSymbol(local.Syntax.SpanStart, cancellationToken))
            || !HasLinearAssignments(block, statement, invocation))
        {
            return null;
        }

        var writes = DelegateWrites(local, block, model, cancellationToken).ToArray();
        if (writes.Any(write => !HttpSymbols.Same(local.Local.ContainingSymbol, model.GetEnclosingSymbol(write.Syntax.SpanStart, cancellationToken))))
        {
            return null;
        }

        var reaching = writes.Where(write => write.Syntax.SpanStart < invocation.Span.End)
            .Select(write => DefiniteDelegateAssignment(write, block, invocation)).ToArray();
        if (reaching.Any(assignment => !assignment.IsDefinite))
        {
            return null;
        }

        var assignments = reaching.Select(assignment => assignment.Operation).OfType<IAssignmentOperation>().ToArray();
        var overwrite = Array.FindLastIndex(assignments, assignment => assignment is ISimpleAssignmentOperation);
        (IOperation Operation, TScope Scope)[] initial = overwrite < 0
            ? [.. variable.ChildNodes().OfType<EqualsValueClauseSyntax>()
                .Select(initializer => model.GetOperation(initializer.Value, cancellationToken)).OfType<IOperation>()
                .Select(operation => (operation, scope))]
            : [(assignments[overwrite].Value, scope)];
        return assignments.Skip(overwrite + 1).Cast<ICompoundAssignmentOperation>()
            .Aggregate<ICompoundAssignmentOperation, (IOperation Operation, TScope Scope)[]?>(initial,
                (operands, assignment) => ApplyDelegateAssignment(operands, assignment, scope, resolve, cancellationToken));
    }

    private static (IOperation Operation, TScope Scope)[]? ApplyDelegateAssignment<TScope>(
        (IOperation Operation, TScope Scope)[]? operands, ICompoundAssignmentOperation assignment, TScope scope,
        Func<IOperation, TScope, (IOperation Operation, TScope Scope)> resolve, CancellationToken cancellationToken)
    {
        if (operands is null)
        {
            return null;
        }

        return assignment.OperatorKind == BinaryOperatorKind.Add ? [.. operands, (assignment.Value, scope)]
            : RemoveDelegateOperands(operands, (assignment.Value, scope), resolve, cancellationToken);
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

    private static (bool IsDefinite, IAssignmentOperation? Operation) DefiniteDelegateAssignment(ILocalReferenceOperation write,
        BlockSyntax block, StatementSyntax invocation)
    {
        if (write.Parent is not IAssignmentOperation assignment
            || assignment.Syntax.Parent is not ExpressionStatementSyntax statement
            || !block.Statements.Any(candidate => candidate.Span == statement.Span))
        {
            return default;
        }

        if (statement.Span == invocation.Span)
        {
            return (true, null);
        }

        return assignment is ISimpleAssignmentOperation or ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract, OperatorMethod: null }
            ? (true, assignment) : default;
    }
}
