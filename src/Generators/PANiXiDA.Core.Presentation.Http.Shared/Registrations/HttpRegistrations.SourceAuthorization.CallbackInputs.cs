using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private IEnumerable<IOperation?> ExternalCallbackInputs(IArgumentOperation callback)
    {
        var call = (IInvocationOperation)callback.Parent!;
        if (call.TargetMethod is not { ContainingType.SpecialType: SpecialType.System_Array, Name: nameof(Array.ForEach) or nameof(Array.ConvertAll) })
        {
            return [null];
        }

        var array = HttpOperations.Unwrap(call.Arguments.First(argument => argument.Parameter!.Ordinal == 0).Value)!;
        if (HttpOperations.IsEmptyEnumeration(array, static operand => operand))
        {
            return [];
        }

        var inputType = call.TargetMethod.TypeArguments[0];
        if (!IsDelegateType(inputType) && !IsBuilderType(inputType, routeBuilder))
        {
            return [null];
        }

        return array switch
        {
            IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues,
            ICollectionExpressionOperation collection when collection.Elements.All(element => element is not ISpreadOperation) => collection.Elements,
            _ => new IOperation?[] { null }
        };
    }

    private readonly struct ExternalCallbackInvocation(ScopedOperation site, IOperation? input)
    {
        internal ScopedOperation Site { get; } = site;
        internal IOperation? Input { get; } = input;
    }
}
