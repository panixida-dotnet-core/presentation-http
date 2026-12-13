using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed class HttpHandlerValue(IOperation? operation, IReadOnlyList<IMethodSymbol> scope,
    Func<IOperation, HttpHandlerValue>? resolve = null, object? scopeIdentity = null)
{
    internal IOperation? Operation { get; } = operation;
    internal IReadOnlyList<IMethodSymbol> Scope { get; } = scope;
    internal Func<IOperation, HttpHandlerValue>? Resolve { get; } = resolve;
    private object? ScopeIdentity { get; } = scopeIdentity;

    internal HttpHandlerValue WithOperation(IOperation? operation) => new(operation, Scope, Resolve, ScopeIdentity);

    internal bool SameBinding(HttpHandlerValue other) =>
        ReferenceEquals(ScopeIdentity, other.ScopeIdentity) && HttpOperations.SameSyntax(Operation, other.Operation!);
}
