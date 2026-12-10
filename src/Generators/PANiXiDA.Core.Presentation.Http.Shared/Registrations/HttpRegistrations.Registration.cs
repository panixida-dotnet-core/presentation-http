using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    internal sealed class Registration(IInvocationOperation call, IOperation? handler, IInvocationOperation[] conventions, IInvocationOperation[][] groupAuthorization)
    {
        internal IInvocationOperation Call { get; } = call;
        internal IOperation? Handler { get; } = handler;
        internal IInvocationOperation[] Conventions { get; } = conventions;
        internal IInvocationOperation[][] GroupAuthorization { get; } = groupAuthorization;

        internal IMethodSymbol? HandlerMethod => Handler switch
        {
            IMethodReferenceOperation method => method.Method,
            IAnonymousFunctionOperation lambda => lambda.Symbol,
            _ => null
        };
    }
}
