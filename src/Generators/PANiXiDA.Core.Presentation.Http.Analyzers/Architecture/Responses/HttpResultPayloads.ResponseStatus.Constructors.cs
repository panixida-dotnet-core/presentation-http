using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ConstructorInitializersSetStatus(SyntaxNode declaration, SemanticModel model, ResponseScope scope, List<ResponseScope> inspected)
    {
        var chain = ChainedConstructorScope(declaration, model, scope);
        var status = ConstructorStatusSites(scope, chain).Aggregate(false,
            (current, initializer) => ResponseStatusIn(initializer.Syntax, initializer.Syntax, initializer.Model, scope, inspected, current));
        return chain is null ? status : AccessesResponse(chain, inspected) || status && !MayRestoreOk(chain, inspected);
    }

    private bool ConstructorInitializersMayRestoreOk(SyntaxNode declaration, SemanticModel model, ResponseScope scope, List<ResponseScope> inspected)
    {
        var chain = ChainedConstructorScope(declaration, model, scope);
        return ConstructorStatusSites(scope, chain).Any(initializer => MayRestoreOkIn(initializer.Syntax, initializer.Syntax, null, initializer.Model, scope, inspected))
            || chain is not null && MayRestoreOk(chain, inspected);
    }

    private IEnumerable<(SyntaxNode Syntax, SemanticModel Model)> ConstructorStatusSites(ResponseScope scope, ResponseScope? chain)
    {
        foreach (var initializer in HttpOperations.ConstructorInitializers(scope.Method, symbols.Compilation, cancellationToken))
        {
            yield return (initializer.Syntax, initializer.SemanticModel!);
        }

        if (chain?.Invocation!.Call is { Syntax: ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax } call)
        {
            yield return (call.Syntax, call.SemanticModel!);
        }
    }

    private ResponseScope? ChainedConstructorScope(SyntaxNode declaration, SemanticModel model, ResponseScope scope)
    {
        if (model.GetOperation(declaration, cancellationToken) is IConstructorBodyOperation
            { Initializer: IExpressionStatementOperation { Operation: IInvocationOperation call } })
        {
            return new ResponseScope(call.TargetMethod, scope, new ResponseInvocation(call, scope));
        }

        return HttpOperations.ImplicitBaseConstructor(scope.Method, symbols.Compilation) is { } parent
            ? new ResponseScope(parent, scope, new ResponseInvocation(scope.Invocation!.Call, scope, parent)) : null;
    }

    private static SyntaxNode? ResponseBodyRegion(SyntaxNode declaration) => declaration switch
    {
        ConstructorDeclarationSyntax constructor => (SyntaxNode?)constructor.Body ?? constructor.ExpressionBody,
        TypeDeclarationSyntax => null,
        _ => declaration
    };
}
