using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<ScopedOperation?> ExternalCallbackInputs(ScopedOperation use)
    {
        if (use.Operation.Parent is not IInvocationOperation call || !IsKnownArrayCallback(call))
        {
            return [null];
        }

        var array = CallbackArrayOrigin(use.With(call.Arguments.First(argument => argument.Parameter!.Ordinal == 0).Value));
        if (HttpOperations.IsEmptyEnumeration(array.Operation, static operand => operand))
        {
            return [];
        }

        var inputType = HttpTypeArguments.Bind(call.TargetMethod.TypeArguments[0], symbols.Compilation, use.Scope.MethodPath());
        if (!IsDelegateType(inputType) && !IsBuilderType(inputType, routeBuilder))
        {
            return [null];
        }

        return array.Operation switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues.Select(element => (ScopedOperation?)array.With(element)),
            ICollectionExpressionOperation collection when collection.Elements.All(element => element is not ISpreadOperation) =>
                collection.Elements.Select(element => (ScopedOperation?)array.With(element)),
            _ => [null]
        };
    }

    private static bool IsKnownArrayCallback(IInvocationOperation call) => call.TargetMethod is
    { ContainingType.SpecialType: SpecialType.System_Array, Name: nameof(Array.ForEach) or nameof(Array.ConvertAll) };

    private readonly struct ExternalCallbackInvocation(ScopedOperation site, ScopedOperation? input, bool neverInvoked)
    {
        internal ScopedOperation Site { get; } = site;
        internal ScopedOperation? Input { get; } = input;
        internal bool NeverInvoked { get; } = neverInvoked;
    }
}
