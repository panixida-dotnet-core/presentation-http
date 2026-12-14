using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    internal static bool IsKnownLockObject(IOperation? operation, Func<IOperation, IOperation> resolve, Compilation compilation,
        CancellationToken cancellationToken)
    {
        var value = operation is null ? null : Unwrap(resolve(operation));
        HashSet<IFieldSymbol>? inspected = null;
        while (value is IFieldReferenceOperation { Field.IsReadOnly: true } reference)
        {
            var field = reference.Field.OriginalDefinition;
            inspected ??= new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default);
            if (!inspected.Add(field))
            {
                return false;
            }

            value = Unwrap(StableReadonlyFieldInitializer(field, compilation, cancellationToken));
        }

        return value is IObjectCreationOperation or IArrayCreationOperation or IInstanceReferenceOperation
            or { ConstantValue: { HasValue: true, Value: not null } };
    }
}
