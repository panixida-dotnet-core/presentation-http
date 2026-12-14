using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private static bool IsDisposalSite(SyntaxNode node) => node is UsingStatementSyntax
        or LocalDeclarationStatementSyntax { UsingKeyword.RawKind: (int)SyntaxKind.UsingKeyword };

    private bool ResponseStatusAfterDisposal(SyntaxNode site, SyntaxNode declaration, SyntaxNode? returnSite, SemanticModel model,
        ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        var exit = HttpOperations.SuspensionSite(site);
        if (!IsResponseExpression(site, declaration, returnSite, model, scope, required: false)
            || !ObservesResponseStatus(exit, scope, required: false))
        {
            return nonOk;
        }

        var required = IsResponseExpression(site, declaration, returnSite, model, scope, required: true)
            && ObservesResponseStatus(exit, scope, required: true);
        return DisposalResponseScopes(model.GetOperation(site, cancellationToken)!, scope).Reverse()
            .Aggregate(nonOk, (status, target) => required && target.NonNull && AccessesResponse(target.Scope, inspected)
                || status && !MayRestoreOk(target.Scope, inspected));
    }

    private IEnumerable<(ResponseScope Scope, bool NonNull)> DisposalResponseScopes(IOperation operation, ResponseScope scope)
    {
        var targets = operation is IUsingOperation statement
            ? HttpOperations.DisposalTargets(statement.Resources, statement.IsAsynchronous, symbols.Compilation, Resolve)
            : HttpOperations.DisposalTargets(((IUsingDeclarationOperation)operation).DeclarationGroup,
                ((IUsingDeclarationOperation)operation).IsAsynchronous, symbols.Compilation, Resolve);
        return targets.Select(target => BindResponseDisposal(operation, target.Resource, target.Method, scope));

        IOperation Resolve(IOperation resource) => ResponseArgumentOrigin(resource, scope);
    }

    private (ResponseScope Scope, bool NonNull) BindResponseDisposal(IOperation operation, IOperation resource, IMethodSymbol method, ResponseScope scope)
    {
        var (value, origin) = ResolveResponseArgument(resource, scope);
        var creation = HttpOperations.Unwrap(value) as IObjectCreationOperation;
        var parent = creation?.Constructor is { } constructor
            ? new ResponseScope(constructor, origin, new ResponseInvocation(creation, origin, constructor)) : origin;
        return (new ResponseScope(method, parent, new ResponseInvocation(operation, scope, method)), creation is not null);
    }
}
