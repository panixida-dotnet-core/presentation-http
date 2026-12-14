using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static bool CanInspectImplementation(IMethodSymbol method, Compilation compilation)
    {
        var canOverride = method.IsVirtual || method.IsOverride || method.IsAbstract;
        return (!canOverride || method.IsSealed || method.ContainingType.IsSealed)
            && ImplementationDeclarations(method).Any(reference => compilation.ContainsSyntaxTree(reference.SyntaxTree));
    }

    internal static IEnumerable<IOperation> MethodBodies(IMethodSymbol method, Compilation compilation, CancellationToken cancellationToken)
    {
        foreach (var reference in HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences)
        {
            var declaration = reference.GetSyntax(cancellationToken);
            var model = compilation.GetSemanticModel(declaration.SyntaxTree);
            if (model.GetOperation(declaration, cancellationToken) is { } operation)
            {
                yield return operation is ILocalFunctionOperation local ? local.Body! : operation;
            }
        }
    }

    internal static IEnumerable<IInvocationOperation> Invocations(IMethodSymbol method, Compilation compilation, CancellationToken cancellationToken)
    {
        return HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences
            .Where(reference => compilation.ContainsSyntaxTree(reference.SyntaxTree))
            .SelectMany(reference => Invocations(reference.GetSyntax(cancellationToken), compilation, cancellationToken));
    }

    private static IEnumerable<IInvocationOperation> Invocations(SyntaxNode declaration, Compilation compilation, CancellationToken cancellationToken)
    {
        var model = compilation.GetSemanticModel(declaration.SyntaxTree);
        var invocations = declaration.DescendantNodes(node => node is not (AttributeListSyntax or BaseParameterListSyntax))
            .OfType<InvocationExpressionSyntax>();
        return invocations.Select(syntax => model.GetOperation(syntax, cancellationToken)).OfType<IInvocationOperation>();
    }

    internal static IOperation? Unwrap(IOperation? operation, bool retainValueConversions = false)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation { IsImplicit: true, OperatorMethod: null } conversion when !retainValueConversions
                    || !(conversion.ConstantValue.HasValue || IsValueConversion(conversion)):
                    operation = conversion.Operand;
                    break;
                case IDelegateCreationOperation creation:
                    operation = creation.Target;
                    break;
                default:
                    return operation;
            }
        }
    }

    internal static IOperation? ResolveLocalValue(IOperation? operation, CancellationToken cancellationToken, bool retainValueConversions = false)
    {
        var value = Unwrap(operation, retainValueConversions);
        while (value is ILocalReferenceOperation local)
        {
            value = Unwrap(LocalValue(local, cancellationToken), retainValueConversions);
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
            ? invocation.Arguments.FirstOrDefault(argument => argument.Parameter!.Ordinal == 0)
            : null;
    }

    internal static bool IsDeclaredBy(IInvocationOperation call, INamedTypeSymbol? type)
    {
        var declaration = (call.TargetMethod.ReducedFrom ?? call.TargetMethod).ContainingType;
        return HttpSymbols.Same(declaration.IsExtension ? declaration.ContainingType : declaration, type);
    }

    internal static IOperation? LocalValue(ILocalReferenceOperation local, CancellationToken cancellationToken, ExpressionStatementSyntax? compoundWrite = null)
    {
        if (LocalDeclaration(local, cancellationToken) is not { } declaration
            || declaration.Variable.Initializer?.Value is not { } value)
        {
            return null;
        }

        var currentWrite = compoundWrite?.Parent == declaration.Block
            && declaration.Model.AnalyzeControlFlow(declaration.Statement, compoundWrite).EntryPoints.IsEmpty ? local.Syntax : null;
        if (!AreReferencesReadOnly(local.Local, declaration.Block, declaration.Model, cancellationToken, currentWrite))
        {
            return null;
        }

        while (value is CheckedExpressionSyntax overflow)
        {
            value = overflow.Expression;
        }

        return declaration.Model.GetOperation(value, cancellationToken);
    }

    private static (SemanticModel Model, VariableDeclaratorSyntax Variable, LocalDeclarationStatementSyntax Statement, BlockSyntax Block)?
        LocalDeclaration(ILocalReferenceOperation local, CancellationToken cancellationToken)
    {
        var model = local.SemanticModel;
        if (model is null || local.Local.DeclaringSyntaxReferences.Length != 1
            || local.Local.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken) is not VariableDeclaratorSyntax
            {
                Parent.Parent: LocalDeclarationStatementSyntax { Parent: BlockSyntax block } statement
            } variable
            || statement.SyntaxTree != local.Syntax.SyntaxTree || statement.SpanStart >= local.Syntax.SpanStart
            || !block.Span.Contains(local.Syntax.Span))
        {
            return null;
        }

        return (model, variable, statement, block);
    }

    internal static bool IsUnmodified(IParameterReferenceOperation reference, CancellationToken cancellationToken)
    {
        return reference.SemanticModel is { } model
            && AreReferencesReadOnly(reference.Parameter, model.SyntaxTree.GetRoot(cancellationToken), model, cancellationToken);
    }

    private static bool AreReferencesReadOnly(ISymbol symbol, SyntaxNode scope, SemanticModel model, CancellationToken cancellationToken,
        SyntaxNode? ignoredReference = null)
    {
        foreach (var identifier in scope.DescendantNodes().OfType<IdentifierNameSyntax>().Where(node => node.Identifier.ValueText == symbol.Name))
        {
            var reference = model.GetOperation(identifier, cancellationToken);
            var referenced = reference switch
            {
                ILocalReferenceOperation local => (ISymbol)local.Local,
                IParameterReferenceOperation parameter => parameter.Parameter,
                _ => null
            };
            if (!HttpSymbols.Same(referenced, symbol))
            {
                continue;
            }

            if (identifier.Span != ignoredReference?.Span && IsWriteReference(reference!, identifier, scope))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsWriteReference(IOperation reference, IdentifierNameSyntax identifier, SyntaxNode scope)
    {
        return reference.Parent is IAssignmentOperation assignment && assignment.Target == reference
            || reference.Parent is IIncrementOrDecrementOperation
            || reference.Parent is IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
            || DeconstructionWrite(reference) is not null
            || identifier.Ancestors().TakeWhile(node => node != scope).Any(node => node is RefExpressionSyntax);
    }

    internal static bool SameSyntax(IOperation? left, IOperation right)
    {
        return left is not null && left.Syntax.SyntaxTree == right.Syntax.SyntaxTree && left.Syntax.Span == right.Syntax.Span;
    }
}
