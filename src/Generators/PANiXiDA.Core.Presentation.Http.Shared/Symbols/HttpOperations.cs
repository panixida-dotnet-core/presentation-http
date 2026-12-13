using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static class HttpOperations
{
    internal static bool CanInspectImplementation(IMethodSymbol method, Compilation compilation)
    {
        var canOverride = method.IsVirtual || method.IsOverride || method.IsAbstract;
        return (!canOverride || method.IsSealed || method.ContainingType.IsSealed)
            && HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences.Any(reference => compilation.ContainsSyntaxTree(reference.SyntaxTree));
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

    internal static IEnumerable<IOperation?> ReturnValues(IOperation? body, Compilation? reachabilityCompilation)
    {
        return body switch
        {
            null or IAnonymousFunctionOperation or ILocalFunctionOperation => [],
            IReturnOperation result => reachabilityCompilation is null || IsReachable(result, reachabilityCompilation) ? [result.ReturnedValue] : [],
            _ => body.ChildOperations.SelectMany(child => ReturnValues(child, reachabilityCompilation))
        };
    }

    private static bool IsReachable(IReturnOperation result, Compilation compilation)
    {
        return result.Syntax is not ReturnStatementSyntax statement
            || compilation.GetSemanticModel(statement.SyntaxTree).AnalyzeControlFlow(statement)!.StartPointIsReachable;
    }

    internal static IEnumerable<IInvocationOperation> Invocations(IMethodSymbol method, Compilation compilation, CancellationToken cancellationToken,
        bool includeNestedFunctions = true)
    {
        return HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences
            .Where(reference => compilation.ContainsSyntaxTree(reference.SyntaxTree))
            .SelectMany(reference => Invocations(reference.GetSyntax(cancellationToken), compilation, includeNestedFunctions, cancellationToken));
    }

    internal static IEnumerable<IInvocationOperation> Invocations(SyntaxNode declaration, Compilation compilation, bool includeNestedFunctions,
        CancellationToken cancellationToken)
    {
        var model = compilation.GetSemanticModel(declaration.SyntaxTree);
        var invocations = declaration.DescendantNodes(node => node is not (AttributeListSyntax or BaseParameterListSyntax)
            && (includeNestedFunctions || node == declaration || node is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)))
            .OfType<InvocationExpressionSyntax>();
        return invocations.Select(syntax => model.GetOperation(syntax, cancellationToken)).OfType<IInvocationOperation>();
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

    internal static IOperation DelegateReceiver(IInvocationOperation invocation)
    {
        var receiver = invocation.Instance!;
        if (receiver is not IConditionalAccessInstanceOperation)
        {
            return receiver;
        }

        var operation = invocation.Parent;
        while (operation is not IConditionalAccessOperation)
        {
            operation = operation!.Parent;
        }

        return ((IConditionalAccessOperation)operation).Operation;
    }

    internal static IOperation[] DelegateCoalesceOperands(ICoalesceOperation coalesce, IOperation? resolved) => resolved switch
    {
        { ConstantValue: { HasValue: true, Value: null } } => [coalesce.WhenNull],
        IAnonymousFunctionOperation or IMethodReferenceOperation => [coalesce.Value],
        _ => [coalesce.Value, coalesce.WhenNull]
    };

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

        if (!AreReferencesReadOnly(local.Local, block, model, cancellationToken))
        {
            return null;
        }

        while (value is CheckedExpressionSyntax overflow)
        {
            value = overflow.Expression;
        }

        return model.GetOperation(value, cancellationToken);
    }

    internal static bool IsUnmodified(IParameterReferenceOperation reference, CancellationToken cancellationToken)
    {
        return reference.SemanticModel is { } model
            && AreReferencesReadOnly(reference.Parameter, model.SyntaxTree.GetRoot(cancellationToken), model, cancellationToken);
    }

    private static bool AreReferencesReadOnly(ISymbol symbol, SyntaxNode scope, SemanticModel model, CancellationToken cancellationToken)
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

            if (reference!.Parent is IAssignmentOperation assignment && assignment.Target == reference
                || reference.Parent is IIncrementOrDecrementOperation
                || reference.Parent is IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
                || identifier.Ancestors().TakeWhile(node => node != scope).Any(node => node is RefExpressionSyntax or AssignmentExpressionSyntax
                { Left: TupleExpressionSyntax }))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool SameSyntax(IOperation? left, IOperation right)
    {
        return left is not null && left.Syntax.SyntaxTree == right.Syntax.SyntaxTree && left.Syntax.Span == right.Syntax.Span;
    }

    internal static bool SameArgumentOrigins(IEnumerable<IArgumentOperation> left, IEnumerable<IArgumentOperation> right,
        Func<IOperation, IOperation> leftOrigin, Func<IOperation, IOperation> rightOrigin)
    {
        return left.Select(argument => leftOrigin(argument.Value).Syntax.GetLocation())
            .SequenceEqual(right.Select(argument => rightOrigin(argument.Value).Syntax.GetLocation()));
    }
}
