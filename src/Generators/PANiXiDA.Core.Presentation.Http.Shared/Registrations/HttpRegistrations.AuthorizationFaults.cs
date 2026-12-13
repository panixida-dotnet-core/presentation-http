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
            && IsReachableMappingFault(node, declaration, model, scope));
    }

    private bool IsReachableMappingFault(SyntaxNode thrown, SyntaxNode declaration, SemanticModel model, MappingScope scope)
    {
        return thrown.Ancestors().TakeWhile(ancestor => ancestor != declaration)
            .Select(ancestor => model.GetOperation(ancestor, cancellationToken)).OfType<IConditionalOperation>()
            .All(conditional => conditional.Condition.Syntax.Span.Contains(thrown.Span)
                || ScopedOrigin(new ScopedOperation(scope, conditional.Condition), expandFactories: false).Operation.ConstantValue.Value is not bool selected
                || conditional.WhenTrue.Syntax.Span.Contains(thrown.Span) == selected);
    }

    private static bool CaughtBeforeMappingPolicy(SyntaxNode thrown, SyntaxNode policy, SyntaxNode declaration) => thrown.Ancestors()
        .TakeWhile(ancestor => ancestor != declaration).OfType<TryStatementSyntax>().Any(attempt =>
            attempt.Block.Span.Contains(thrown.Span) && !attempt.Block.Span.Contains(policy.Span)
            && attempt.Catches.Any(clause => clause is { Declaration: null, Filter: null }));
}
