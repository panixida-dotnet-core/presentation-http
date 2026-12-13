using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool MappingCanFaultBefore(ScopedOperation policy, SyntaxNode? registration)
    {
        var scope = policy.Scope;
        if (!HttpSymbols.MethodImplementation(scope.Method).IsAsync)
        {
            return false;
        }

        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return HttpOperations.ExecutableNodes(declaration).Any(node => node is (ThrowStatementSyntax or ThrowExpressionSyntax)
            && node.Span.End < policy.Syntax.Span.End && (registration is null || registration.Span.End < node.Span.End)
            && !CaughtBeforeMappingPolicy(node, policy.Syntax, declaration)
            && IsReachableMappingFault(model.GetOperation(node, cancellationToken), scope));
    }

    private bool IsReachableMappingFault(IOperation? operation, MappingScope scope)
    {
        for (var current = operation; current?.Parent is { } parent; current = parent)
        {
            if (parent is IConditionalOperation conditional && current != conditional.Condition
                && ScopedOrigin(new ScopedOperation(scope, conditional.Condition), expandFactories: false).Operation.ConstantValue.Value is bool selected
                && (current == conditional.WhenTrue) != selected)
            {
                return false;
            }
        }

        return true;
    }

    private static bool CaughtBeforeMappingPolicy(SyntaxNode thrown, SyntaxNode policy, SyntaxNode declaration) => thrown.Ancestors()
        .TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>().Any(attempt =>
            attempt.Block.Span.Contains(thrown.Span) && !attempt.Block.Span.Contains(policy.Span)
            && attempt.Catches.Any(clause => clause is { Declaration: null, Filter: null }));
}
