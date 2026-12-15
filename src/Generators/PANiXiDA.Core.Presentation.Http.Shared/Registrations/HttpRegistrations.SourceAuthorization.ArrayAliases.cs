using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private ScopedOperation CallbackArrayOrigin(ScopedOperation value)
    {
        var array = value.With(HttpOperations.Unwrap(value.Operation)!);
        while (CallbackArrayAlias(array) is { } alias)
        {
            array = alias.With(HttpOperations.Unwrap(alias.Operation)!);
        }

        return array;
    }

    private ScopedOperation? CallbackArrayAlias(ScopedOperation array) => array.Operation switch
    {
        ILocalReferenceOperation local when IsStableCallbackArrayAlias(local, local.Local)
            && HttpOperations.LocalValue(local, cancellationToken, includeSwitchSections: true) is { } initializer =>
            new ScopedOperation(DeclaringScope(array.Scope, (IMethodSymbol)local.Local.ContainingSymbol), initializer),
        IParameterReferenceOperation parameter when IsStableCallbackArrayAlias(parameter, parameter.Parameter) =>
            ParameterSource(array.Scope, parameter),
        _ => null
    };

    private bool IsStableCallbackArrayAlias(IOperation reference, ISymbol symbol)
    {
        var model = reference.SemanticModel!;
        return HttpOperations.CollectionUsesAreKnown(model.SyntaxTree.GetRoot(cancellationToken), model, symbol,
            use => HttpOperations.SameSyntax(use, reference) || IsCallbackArrayRead(use), cancellationToken);
    }

    private static bool IsCallbackArrayRead(IOperation reference)
    {
        var parent = reference.Parent;
        while (parent is IConversionOperation { OperatorMethod: null })
        {
            parent = parent.Parent;
        }

        return parent is IArgumentOperation { Parameter.Ordinal: 0, Parent: IInvocationOperation call } && IsKnownArrayCallback(call);
    }
}
