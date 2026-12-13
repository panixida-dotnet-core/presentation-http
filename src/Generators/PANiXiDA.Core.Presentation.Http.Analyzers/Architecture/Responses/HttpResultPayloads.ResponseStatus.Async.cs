using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private static readonly string[] s_awaitableTypes =
        [HttpMetadataNames.Task, HttpMetadataNames.TaskOfValue, HttpMetadataNames.ValueTask, HttpMetadataNames.ValueTaskOfValue];

    private bool CanProveAsyncResponseStatus(SyntaxNode expression, ResponseScope scope)
    {
        if (!scope.Method.IsAsync || scope.Invocation is not { } invocation || IsAwaitedResponseInvocation(invocation))
        {
            return true;
        }

        var declaration = HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        return !ResponseNodes(declaration).Any(node => node.SpanStart <= expression.SpanStart
            && node.ChildTokens().Any(token => token.IsKind(SyntaxKind.AwaitKeyword)));
    }

    private bool IsAwaitedResponseInvocation(ResponseInvocation invocation)
    {
        var scope = invocation.Scope;
        var declaration = HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return ResponseNodes(declaration).OfType<AwaitExpressionSyntax>().Any(awaitExpression =>
            HttpOperations.SameSyntax(ResponseAwaitedOperand(model.GetOperation(awaitExpression.Expression, cancellationToken)), invocation.Call)
            && IsResponseExpression(awaitExpression, declaration, scope.ReturnSite, model, scope, required: true));
    }

    private IOperation? ResponseAwaitedOperand(IOperation? operation)
    {
        var operand = HttpOperations.ResolveLocalValue(operation, cancellationToken);
        if (operand is IInvocationOperation configure && configure.TargetMethod.Name == nameof(Task.ConfigureAwait)
            && s_awaitableTypes.Any(name => HttpSymbols.Same(symbols.Compilation.GetTypeByMetadataName(name),
                configure.TargetMethod.ContainingType.OriginalDefinition)))
        {
            return HttpOperations.ResolveLocalValue(configure.Instance, cancellationToken);
        }

        return operand;
    }
}
