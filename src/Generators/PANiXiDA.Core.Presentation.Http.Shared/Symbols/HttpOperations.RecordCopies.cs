using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Symbols;

internal static partial class HttpOperations
{
    private static IEnumerable<IMethodSymbol> RecordCopyMethods(IWithOperation copy, INamedTypeSymbol recordType, Func<IOperation, IOperation> resolve)
    {
        var operand = Unwrap(resolve(copy.Operand))!;
        if (operand.ConstantValue is { HasValue: true, Value: null })
        {
            return [];
        }

        for (var type = KnownReceiverType(operand) ?? recordType; type is not null; type = type.BaseType)
        {
            var constructor = HttpSymbols.SingleOrDefaultIfUnique(type.InstanceConstructors.Where(static candidate =>
                !candidate.IsImplicitlyDeclared && IsRecordCopyConstructor(candidate)));
            if (constructor is not null)
            {
                return [constructor];
            }
        }

        return [];
    }

    private static bool IsRecordCopyConstructor(IMethodSymbol method) => method.ContainingType is { IsRecord: true, TypeKind: TypeKind.Class } type
        && method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None && HttpSymbols.Same(method.Parameters[0].Type, type);
}
