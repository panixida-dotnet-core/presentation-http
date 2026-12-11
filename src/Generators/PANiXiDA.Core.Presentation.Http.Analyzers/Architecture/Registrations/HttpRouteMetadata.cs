using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Registrations;

internal static class HttpRouteMetadata
{
    internal const string RequestTypeArgument = "requestType";

    internal static ImmutableArray<ITypeSymbol> ContractTypes(IInvocationOperation call, string typeArgument)
    {
        var types = call.TargetMethod.TypeArguments;
        var value = HttpOperations.Argument(call, typeArgument)?.Value;
        return HttpOperations.Unwrap(value) is ITypeOfOperation typeOf ? types.Add(typeOf.TypeOperand) : types;
    }

    internal static bool ProducesOk(IInvocationOperation call)
    {
        var status = HttpOperations.Argument(call, HttpMemberNames.StatusCodeParameter)!.Value;
        return status.ConstantValue is { HasValue: true, Value: HttpConventions.OkStatusCode };
    }
}
