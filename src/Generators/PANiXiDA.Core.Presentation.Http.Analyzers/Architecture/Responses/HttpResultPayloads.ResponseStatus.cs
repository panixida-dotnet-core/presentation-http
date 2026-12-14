using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private const string StatusCodeProperty = "StatusCode";
    private const string RedirectMethod = "Redirect";
    private const string ClearMethod = "Clear";

    private bool AccessesResponse(ResultPath path)
    {
        var inspected = new List<ResponseScope>();
        var scopes = path.Execution.Where(frame => !reachableOnly || frame.Invocation is null)
            .Select(frame => new ResponseScope(frame.Method, resolver: resolveHandlerValue, resultFrames: path.Execution));
        return reachableOnly
            ? scopes.Aggregate(false, (nonOk, scope) => AccessesResponse(scope, inspected) || nonOk && !MayRestoreOk(scope, inspected))
            : scopes.Any(scope => AccessesResponse(scope, inspected));
    }

    private bool AccessesResponse(ResponseScope scope, List<ResponseScope> inspected) =>
        InspectResponseMethod(scope, inspected, declaration => AccessesResponse(declaration, scope, inspected));

    private bool AccessesResponse(SyntaxNode declaration, ResponseScope scope, List<ResponseScope> inspected)
    {
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        if (reachableOnly)
        {
            var initial = scope.Method.MethodKind == MethodKind.Constructor && ConstructorInitializersSetStatus(declaration, model, scope, inspected);
            return ResponseBodyRegion(declaration) is { } body ? ResponseStatusIn(body, declaration, model, scope, inspected, initial) : initial;
        }

        return ResponseExpressions(declaration)
            .Select(expression => model.GetOperation(expression, cancellationToken))
            .Any(operation => HttpSymbols.Same(operation?.Type, httpResponse)
                || operation is IInvocationOperation call && InspectResponseInvocation(new ResponseInvocation(call, scope), inspected,
                    target => AccessesResponse(target, inspected)));
    }

    private bool ResponseStatusAfter(SyntaxNode expression, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, bool nonOk) => expression switch
        {
            IfStatementSyntax conditional => ResponseStatusAfterConditional(conditional, declaration, returnSite, model, scope, inspected, nonOk),
            ConditionalExpressionSyntax conditional => ResponseStatusAfterConditional(conditional, declaration, returnSite, model, scope, inspected, nonOk),
            SwitchStatementSyntax selection => ResponseStatusAfterSwitch(selection, declaration, returnSite, model, scope, inspected, nonOk),
            TryStatementSyntax attempt => ResponseStatusAfterTry(attempt, declaration, returnSite, model, scope, inspected, nonOk),
            _ when IsDisposalSite(expression) => ResponseStatusAfterDisposal(expression, declaration, returnSite, model, scope, inspected, nonOk),
            _ => ResponseStatusAfterOperation(expression, declaration, returnSite, model, scope, inspected, nonOk)
        };

    private bool ResponseStatusAfterOperation(SyntaxNode expression, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        var operation = model.GetOperation(expression, cancellationToken);
        if (IsResponseExpression(expression, declaration, returnSite, model, scope, required: true)
            && ObservesResponseStatus(expression, scope, required: true)
            && WritesResponseStatus(operation, scope, inspected, mayWriteOk: false))
        {
            return !PendingResetMayWin(expression, model, scope, inspected);
        }

        return nonOk && !(IsResponseExpression(expression, declaration, returnSite, model, scope, required: false)
            && ObservesResponseStatus(expression, scope, required: false)
            && WritesResponseStatus(operation, scope, inspected, mayWriteOk: true));
    }

    private bool MayRestoreOk(ResponseScope scope, List<ResponseScope> inspected) =>
        InspectResponseMethod(scope, inspected, declaration =>
        {
            var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
            return scope.Method.MethodKind == MethodKind.Constructor && ConstructorInitializersMayRestoreOk(declaration, model, scope, inspected)
                || ResponseBodyRegion(declaration) is { } body && MayRestoreOkIn(body, declaration, scope.ReturnSite, model, scope, inspected);
        });

    private bool MayRestoreOkIn(SyntaxNode region, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected) => ResponseNodes(region).Prepend(region)
        .Where(node => IsDisposalSite(node) || node != region && node is ExpressionSyntax)
        .Any(expression => IsResponseExpression(expression, declaration, returnSite, model, scope, required: false)
            && ObservesResponseStatus(HttpOperations.SuspensionSite(expression), scope, required: false)
            && MayResetResponseStatus(model.GetOperation(expression, cancellationToken), scope, inspected));

    private bool MayResetResponseStatus(IOperation? operation, ResponseScope scope, List<ResponseScope> inspected) =>
        operation is IUsingOperation or IUsingDeclarationOperation
            ? DisposalResponseScopes(operation, scope).Any(target => MayRestoreOk(target.Scope, inspected))
            : WritesResponseStatus(operation, scope, inspected, mayWriteOk: true);

    private bool WritesResponseStatus(IOperation? operation, ResponseScope scope, List<ResponseScope> inspected, bool mayWriteOk)
    {
        switch (operation)
        {
            case ISimpleAssignmentOperation { Target: IPropertyReferenceOperation property } assignment:
                return AssignmentWritesResponseStatus(assignment, property, scope, inspected, mayWriteOk);
            case IDeconstructionAssignmentOperation deconstruction:
                return DeconstructionWritesResponseStatus(deconstruction, scope, mayWriteOk);
        }

        if (mayWriteOk && MayMutateResponseStatus(operation, scope))
        {
            return true;
        }

        if (CompletedResponseCall(operation, scope) is { } completed)
        {
            return InvocationWritesResponseStatus(new ResponseInvocation(completed, scope, readsReturnValue: true,
                matchesAnyTarget: mayWriteOk, completion: operation), inspected);
        }

        if (operation is IInvocationOperation clear && clear.TargetMethod.Name == ClearMethod && HttpOperations.IsDeclaredBy(clear, responseExtensions))
        {
            return mayWriteOk && TargetsHandlerResponse(HttpOperations.Receiver(clear)!, scope) is not false;
        }

        if (operation is IObjectCreationOperation { Constructor: { } method } creation)
        {
            return InvocationWritesResponseStatus(new ResponseInvocation(creation, scope, method, mayWriteOk), inspected);
        }

        return operation is IInvocationOperation call && (IsFrameworkRedirect(call)
            ? !mayWriteOk && TargetsHandlerResponse(HttpOperations.Receiver(call)!, scope) is true
            : InvocationWritesResponseStatus(new ResponseInvocation(call, scope, matchesAnyTarget: mayWriteOk), inspected));
    }

    private bool InvocationWritesResponseStatus(ResponseInvocation invocation, List<ResponseScope> inspected)
    {
        if (invocation.IncludesDeferredEffects && HttpOperations.IsTaskAggregate(invocation.Invocation, symbols.Compilation))
        {
            return AggregateTasksWriteResponseStatus(invocation, inspected);
        }

        return InspectResponseInvocation(invocation, inspected, target =>
        {
            if (invocation.IncludesDeferredEffects && !target.Method.IsAsync)
            {
                return ForwardedCompletionWritesStatus(target, invocation, inspected);
            }

            return invocation.MatchesAnyTarget ? MayRestoreOk(target, inspected) : AccessesResponse(target, inspected);
        });
    }

    private bool IsFrameworkRedirect(IInvocationOperation call) => call.TargetMethod.Name == RedirectMethod
        && (HttpSymbols.Same(call.TargetMethod.ContainingType, httpResponse)
            || HttpOperations.IsDeclaredBy(call, responseExtensions));

    private static IEnumerable<ExpressionSyntax> ResponseExpressions(SyntaxNode declaration) => ResponseNodes(declaration).OfType<ExpressionSyntax>();

    private static IEnumerable<SyntaxNode> ResponseNodes(SyntaxNode declaration) => HttpOperations.ExecutableNodes(declaration);

    private bool InspectResponseMethod(ResponseScope scope, List<ResponseScope> inspected, Func<SyntaxNode, bool> inspect)
    {
        var method = scope.Method;
        if (!HttpOperations.CanInspectImplementation(method, symbols.Compilation, exactDispatch: HttpOperations.IsObservedAsyncDisposal(scope.Invocation?.Call))
            || reachableOnly && method.IsIterator
            || scope.Invocation is { } invocation && inspected.Any(active => SameResponseInvocation(active, scope, invocation)))
        {
            return false;
        }

        inspected.Add(scope);
        try
        {
            return HttpOperations.ImplementationDeclarations(method).Any(reference =>
                inspect(reference.GetSyntax(cancellationToken)));
        }
        finally
        {
            inspected.RemoveAt(inspected.Count - 1);
        }
    }
}
