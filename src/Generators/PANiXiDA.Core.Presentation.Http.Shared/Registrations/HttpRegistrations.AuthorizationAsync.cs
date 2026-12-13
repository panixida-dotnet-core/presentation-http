using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool RunsBeforeMappingSuspends(ScopedOperation operation, SyntaxNode? registration = null)
    {
        var scope = operation.Scope;
        if (!scope.Method.IsAsync)
        {
            return true;
        }

        var preceding = HttpOperations.ExecutableNodes(MappingDeclaration(scope)).Where(node => node.Span.End < operation.Syntax.Span.End);
        return !preceding.Any(node => (registration is null || registration.Span.End < node.Span.End) && HttpOperations.IsSuspension(node))
            || IsAwaitedMappingHelper(scope);
    }

    private bool IsAwaitedMappingHelper(MappingScope scope)
    {
        if (scope.Caller is not { } caller)
        {
            return false;
        }

        var declaration = MappingDeclaration(caller);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var isAwaited = HttpOperations.ExecutableNodes(declaration).OfType<AwaitExpressionSyntax>().Any(wait => RunsWith(wait, scope.Invocation!.Syntax)
            && HttpOperations.SameSyntax(HttpOperations.AwaitedValue(model.GetOperation(wait.Expression, cancellationToken),
                symbols.Compilation, cancellationToken), scope.Invocation));
        return isAwaited && (caller.Caller is null || IsAwaitedMappingHelper(caller));
    }

    private SyntaxNode MappingDeclaration(MappingScope scope) => scope.Lambda?.Syntax
        ?? HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
}
