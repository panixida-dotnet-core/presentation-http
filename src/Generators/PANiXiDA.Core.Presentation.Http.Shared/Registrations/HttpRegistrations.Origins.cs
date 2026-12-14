using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private const string ApplyMetadata = "ApplyMetadata";
    private const string BuilderArgument = "builder";

    private bool AppliesTo(IInvocationOperation convention, IInvocationOperation registration)
    {
        return RunsWith(convention.Syntax, registration.Syntax)
            && OriginatesAt(HttpOperations.Receiver(convention), registration);
    }

    internal bool AppliesToSingleRegistration(IInvocationOperation convention, IInvocationOperation registration)
    {
        return HttpOperations.SameSyntax(Origin(HttpOperations.Receiver(convention)), registration);
    }

    private bool OriginatesAt(IOperation? receiver, IInvocationOperation registration)
    {
        return Origin(receiver) switch
        {
            IConditionalOperation selection => IncludesRegistration(selection.WhenTrue, registration)
                || IncludesRegistration(selection.WhenFalse!, registration),
            ISwitchExpressionOperation selection => selection.Arms.Any(arm => IncludesRegistration(arm.Value, registration)),
            var origin => HttpOperations.SameSyntax(origin, registration)
        };
    }

    private bool IncludesRegistration(IOperation branch, IInvocationOperation registration)
    {
        return branch.Syntax.Span.Contains(registration.Syntax.Span) && OriginatesAt(branch, registration);
    }

    private IOperation? Origin(IOperation? value, bool resolveLocals = true, bool retainValueConversions = false)
    {
        while (true)
        {
            value = HttpOperations.Unwrap(value, retainValueConversions);
            switch (value)
            {
                case ILocalReferenceOperation local when resolveLocals:
                    var initializer = HttpOperations.LocalValue(local, cancellationToken);
                    if (initializer is null)
                    {
                        return value;
                    }

                    value = initializer;
                    break;
                case IInvocationOperation invocation when
                    HttpOperations.IsDeclaredBy(invocation, symbols.MapBuilder) && invocation.TargetMethod.Name == ApplyMetadata:
                    value = HttpOperations.Argument(invocation, BuilderArgument)!.Value;
                    break;
                case IInvocationOperation invocation when IsFluentConvention(invocation):
                    value = HttpOperations.Receiver(invocation);
                    break;
                default:
                    return value;
            }
        }
    }
}
