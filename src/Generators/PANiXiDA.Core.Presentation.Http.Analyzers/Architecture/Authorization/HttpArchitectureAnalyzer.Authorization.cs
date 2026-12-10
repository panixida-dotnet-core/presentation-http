using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Authorization;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private const string FixAvailable = "true";

    private static void AnalyzeAuthorization(SymbolAnalysisContext context, HttpRegistrations registrations,
        HttpRegistrations.Registration registration, IInvocationOperation[][] groupAuthorization, HashSet<TextSpan> reportedDuplicates)
    {
        var local = registration.Conventions.Where(registrations.IsAuthorization).OrderBy(call => call.Syntax.Span.End).ToArray();
        if (local.Length == 0 && registration.GroupAuthorization.Any(calls => calls.Length == 0)
            && (groupAuthorization.Length == 0 || groupAuthorization.Any(calls => calls.Length == 0)))
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.Authorization, registration.Call.Syntax.GetLocation()));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var call in local)
        {
            var key = HttpAuthorization.Declaration(call);
            if (key is not null && (!seen.Add(key)
                || registration.GroupAuthorization.All(calls => calls.Any(declaration => HttpAuthorization.Declaration(declaration) == key))
                || groupAuthorization.Length > 0
                && groupAuthorization.All(calls => calls.Any(declaration => HttpAuthorization.Declaration(declaration) == key)))
                && reportedDuplicates.Add(call.Syntax.Span))
            {
                var properties = HttpAuthorization.CanRemove(call) && registrations.AppliesToSingleRegistration(call, registration.Call)
                    ? ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.Fix, FixAvailable)
                    : null;
                var expression = ((InvocationExpressionSyntax)call.Syntax).Expression;
                var name = expression.ChildNodes().Prepend(expression).OfType<SimpleNameSyntax>().Last();
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.DuplicateAuthorization, name.GetLocation(), properties, call.TargetMethod.Name));
            }
        }
    }
}
