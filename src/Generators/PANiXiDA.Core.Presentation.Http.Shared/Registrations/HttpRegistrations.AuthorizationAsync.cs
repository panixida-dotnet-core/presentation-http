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

        return CompletesMappingInvocation(caller, scope) && (caller.Caller is null || IsAwaitedMappingHelper(caller));
    }

    private bool CompletesMappingInvocation(MappingScope caller, MappingScope scope)
    {
        var invocation = scope.Invocation!;
        if (!caller.Method.IsAsync)
        {
            var returned = HttpOperations.ResolveLocalValue(ReturnedValue(caller), cancellationToken);
            return HttpOperations.SameSyntax(returned, invocation);
        }

        var declaration = MappingDeclaration(caller);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return HttpOperations.ExecutableNodes(declaration).OfType<AwaitExpressionSyntax>().Any(wait => RunsWith(wait, invocation.Syntax)
            && HttpOperations.SameSyntax(HttpOperations.AwaitedValue(model.GetOperation(wait.Expression, cancellationToken),
                symbols.Compilation, cancellationToken), invocation));
    }

    private SyntaxNode MappingDeclaration(MappingScope scope) => scope.Lambda?.Syntax
        ?? HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
}
