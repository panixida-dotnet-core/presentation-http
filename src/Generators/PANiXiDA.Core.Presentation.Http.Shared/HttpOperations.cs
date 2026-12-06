using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal static class HttpOperations
{
    internal static IEnumerable<IInvocationOperation> Invocations(IMethodSymbol method, Compilation compilation, CancellationToken cancellationToken)
    {
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax(cancellationToken);
            var model = compilation.GetSemanticModel(declaration.SyntaxTree);
            foreach (var syntax in declaration.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetOperation(syntax, cancellationToken) is IInvocationOperation invocation)
                {
                    yield return invocation;
                }
            }
        }
    }

    internal static IOperation? Unwrap(IOperation? operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation { IsImplicit: true, OperatorMethod: null } conversion:
                    operation = conversion.Operand;
                    break;
                case IDelegateCreationOperation creation:
                    operation = creation.Target;
                    break;
                case IParenthesizedOperation parentheses:
                    operation = parentheses.Operand;
                    break;
                default:
                    return operation;
            }
        }
    }

    internal static IOperation? ResolveLocalValue(IOperation? operation, CancellationToken cancellationToken)
    {
        var value = Unwrap(operation);
        while (value is ILocalReferenceOperation local)
        {
            value = Unwrap(LocalValue(local, cancellationToken));
        }

        return value;
    }

    internal static IArgumentOperation? Argument(IInvocationOperation invocation, string name)
    {
        return invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == name);
    }

    internal static IOperation? Receiver(IInvocationOperation invocation)
    {
        return ReceiverArgument(invocation)?.Value ?? invocation.Instance;
    }

    internal static IArgumentOperation? ReceiverArgument(IInvocationOperation invocation)
    {
        return invocation.TargetMethod.IsExtensionMethod && invocation.TargetMethod.ReducedFrom is null
            ? invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0)
            : null;
    }

    internal static bool IsDeclaredBy(IInvocationOperation call, INamedTypeSymbol? type)
    {
        var declaration = (call.TargetMethod.ReducedFrom ?? call.TargetMethod).ContainingType;
        return HttpSymbols.Same(declaration.IsExtension ? declaration.ContainingType : declaration, type);
    }

    internal static IOperation? LocalValue(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        var model = local.SemanticModel;
        if (model is null || local.Local.DeclaringSyntaxReferences.Length != 1
            || local.Local.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken) is not VariableDeclaratorSyntax
            {
                Initializer.Value: { } value,
                Parent.Parent: LocalDeclarationStatementSyntax { Parent: BlockSyntax block } declaration
            }
            || declaration.SyntaxTree != local.Syntax.SyntaxTree || declaration.SpanStart >= local.Syntax.SpanStart
            || !block.Span.Contains(local.Syntax.Span))
        {
            return null;
        }

        foreach (var identifier in block.DescendantNodes().OfType<IdentifierNameSyntax>().Where(node => node.Identifier.ValueText == local.Local.Name))
        {
            if (model.GetOperation(identifier, cancellationToken) is not ILocalReferenceOperation reference
                || !HttpSymbols.Same(reference.Local, local.Local))
            {
                continue;
            }

            if (reference.Parent is IAssignmentOperation assignment && assignment.Target == reference
                || reference.Parent is IIncrementOrDecrementOperation
                || reference.Parent is IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
                || identifier.Ancestors().TakeWhile(node => node != block).Any(node => node is RefExpressionSyntax or AssignmentExpressionSyntax
                { Left: TupleExpressionSyntax }))
            {
                return null;
            }
        }

        while (value is CheckedExpressionSyntax overflow)
        {
            value = overflow.Expression;
        }

        return model.GetOperation(value, cancellationToken);
    }

    internal static bool SameSyntax(IOperation? left, IOperation right)
    {
        return left is not null && left.Syntax.SyntaxTree == right.Syntax.SyntaxTree && left.Syntax.Span == right.Syntax.Span;
    }
}
