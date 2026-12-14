using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool SameResponseInvocation(ResponseScope active, ResponseScope scope, ResponseInvocation current)
    {
        return HttpSymbols.Same(HttpSymbols.MethodDefinition(active.Method), HttpSymbols.MethodDefinition(scope.Method))
            && ReferenceEquals(active.ResolverScope, scope.ResolverScope)
            && active.Invocation is { } previous && SameResponseCall(previous, current)
            && (scope.Method.MethodKind is not (MethodKind.AnonymousFunction or MethodKind.LocalFunction)
                || SameResponseClosure(active.LexicalParent!, scope.LexicalParent!));
    }

    private bool SameResponseCall(ResponseInvocation previous, ResponseInvocation current)
    {
        return HttpOperations.SameSyntax(previous.Call, current.Call)
            && HttpOperations.SameCallArgumentOrigins(previous.Call, current.Call,
                operand => ResponseArgumentOrigin(operand, previous.Scope),
                operand => ResponseArgumentOrigin(operand, current.Scope));
    }

    private bool SameResponseClosure(ResponseScope previous, ResponseScope current)
    {
        return Equals(previous.CreationSite, current.CreationSite)
            && HttpOperations.SameCallArgumentOrigins(previous.Invocation?.Call, current.Invocation?.Call,
                operand => ResponseArgumentOrigin(operand, previous.Invocation!.Scope),
                operand => ResponseArgumentOrigin(operand, current.Invocation!.Scope));
    }

    private IOperation ResponseArgumentOrigin(IOperation operation, ResponseScope scope) => ResolveResponseArgument(operation, scope).Operation;

    private (IOperation Operation, ResponseScope Scope) ResolveResponseArgument(IOperation operation, ResponseScope scope)
    {
        var operand = HttpOperations.ResolveLocalValue(operation, cancellationToken, retainValueConversions: true) ?? operation;
        if (operand is not IParameterReferenceOperation parameter || !HttpOperations.IsUnmodified(parameter, cancellationToken))
        {
            return (operand, scope);
        }

        return ResolveResponseParameter(parameter, scope);
    }

    private (IOperation Operation, ResponseScope Scope) ResolveResponseParameter(IParameterReferenceOperation parameter, ResponseScope scope,
        bool resolveArgument = true)
    {
        if (scope.FindInvocation((IMethodSymbol)parameter.Parameter.ContainingSymbol) is { } source)
        {
            return source.ArgumentsFor(parameter.Parameter, cancellationToken)
                .Select(value => resolveArgument ? ResolveResponseArgument(value, source.Scope) : (value, source.Scope))
                .DefaultIfEmpty((parameter, scope)).First();
        }

        return scope.Resolver?.Invoke(parameter) is { Operation: { } bound } binding
            ? (bound, scope.WithBinding(binding)) : (parameter, scope);
    }

    private sealed class ResponseScope(IMethodSymbol method, ResponseScope? lexicalParent = null, ResponseInvocation? invocation = null,
        Func<IOperation, HttpHandlerValue>? resolver = null, object? resolverScope = null, IReadOnlyList<ResultFrame>? resultFrames = null)
    {
        internal IMethodSymbol Method { get; } = method;
        internal ResponseScope? LexicalParent { get; } = lexicalParent;
        internal ResponseInvocation? Invocation { get; } = invocation;
        internal Location? CreationSite { get; } = invocation?.Call.Syntax.GetLocation();
        internal Func<IOperation, HttpHandlerValue>? Resolver { get; } = resolver ?? lexicalParent?.Resolver;
        internal object? ResolverScope { get; } = resolverScope ?? lexicalParent?.ResolverScope;
        internal IReadOnlyList<ResultFrame> ResultFrames { get; } = resultFrames ?? lexicalParent!.ResultFrames;
        internal SyntaxNode? ReturnSite => ActiveResultFrame?.ReturnSite;

        internal SyntaxNode? SelectedResultBranch(SyntaxNode selection)
        {
            var location = selection.GetLocation();
            return ActiveResultFrame?.Branches.FirstOrDefault(branch => branch.Selection.Equals(location)).Branch;
        }

        private ResultFrame? ActiveResultFrame
        {
            get
            {
                for (var index = ResultFrames.Count - 1; index >= 0; index--)
                {
                    if (MatchesResultFrame(index, this))
                    {
                        return ResultFrames[index];
                    }
                }

                return null;
            }
        }

        private bool MatchesResultFrame(int index, ResponseScope scope)
        {
            var frame = ResultFrames[index];
            if (!HttpSymbols.Same(HttpSymbols.MethodDefinition(frame.Method), HttpSymbols.MethodDefinition(scope.Method)))
            {
                return false;
            }

            return frame.Invocation is { } followed
                ? scope.Invocation is { } executed && HttpOperations.SameSyntax(followed, executed.Call)
                    && MatchesResultFrame(index - 1, executed.Scope)
                : scope.Invocation is null;
        }

        internal ResponseScope WithBinding(HttpHandlerValue binding) =>
            new(Method, LexicalParent, Invocation, binding.Resolve, binding.ScopeIdentity, ResultFrames);

        internal ResponseInvocation? FindInvocation(IMethodSymbol owner)
        {
            return HttpSymbols.Same(HttpSymbols.MethodDefinition(Method), HttpSymbols.MethodDefinition(owner))
                ? Invocation : LexicalParent?.FindInvocation(owner);
        }
    }

    private sealed class ResponseInvocation(IOperation call, ResponseScope scope, bool readsReturnValue = false,
        bool matchesAnyTarget = false, IOperation? completion = null, ResponseInvocation? observedInvocation = null, bool deferredEffectsOnly = false)
    {
        private readonly IMethodSymbol? sourceMethod;

        internal ResponseInvocation(IOperation call, ResponseScope scope, IMethodSymbol method, bool matchesAnyTarget = true)
            : this(call, scope, matchesAnyTarget: matchesAnyTarget)
        {
            sourceMethod = method;
        }

        internal IOperation Call { get; } = call;
        internal IInvocationOperation Invocation => (IInvocationOperation)Call;
        internal IMethodSymbol Method => sourceMethod ?? Invocation.TargetMethod;
        internal ResponseScope Scope { get; } = scope;
        internal bool ReadsReturnValue { get; } = readsReturnValue;
        internal bool MatchesAnyTarget { get; } = matchesAnyTarget;
        internal IOperation? Completion { get; } = completion;
        internal bool DeferredEffectsOnly { get; } = deferredEffectsOnly;
        internal bool IncludesDeferredEffects => Completion is not null || DeferredEffectsOnly;
        internal ResponseInvocation ObservedInvocation => observedInvocation ?? this;

        internal ResponseInvocation WithAnyTarget() => new(Call, Scope, ReadsReturnValue, matchesAnyTarget: true,
            completion: Completion, observedInvocation: observedInvocation, deferredEffectsOnly: DeferredEffectsOnly);

        internal ResponseInvocation ForDeferredEffects() => new(Call, Scope, matchesAnyTarget: true,
            completion: Completion, observedInvocation: observedInvocation, deferredEffectsOnly: true);

        internal ResponseInvocation ForwardCompletion(IInvocationOperation forwarded, ResponseScope scope) => new(forwarded, scope,
            readsReturnValue: !DeferredEffectsOnly, matchesAnyTarget: MatchesAnyTarget, completion: Completion,
            observedInvocation: ObservedInvocation, deferredEffectsOnly: DeferredEffectsOnly);

        internal ResponseInvocation AggregateTask(IInvocationOperation member) => new(member, Scope,
            readsReturnValue: !DeferredEffectsOnly, matchesAnyTarget: MatchesAnyTarget, completion: Completion,
            observedInvocation: observedInvocation, deferredEffectsOnly: DeferredEffectsOnly);

        internal IEnumerable<IOperation> ArgumentsFor(IParameterSymbol parameter, CancellationToken cancellationToken) =>
            HttpOperations.CallParameterValues(Call, parameter, cancellationToken);
    }
}
