using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Pagination;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static void AnalyzeRegistrations(SymbolAnalysisContext context, HttpSymbols symbols, HttpHandlerServices services,
        INamedTypeSymbol endpoint, INamedTypeSymbol? group, HttpRegistrations registrations, SliceComponents components)
    {
        foreach (var location in registrations.MissingAuthorization(endpoint, group))
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.Authorization, location));
        }

        var resultPayloads = new HttpResultPayloads(symbols, context.CancellationToken);
        var groupAuthorization = context.IsGeneratedCode || group is null ? [] : registrations.GroupAuthorization(group).ToArray();
        var externalHandlers = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var reportedDuplicates = new HashSet<TextSpan>();

        foreach (var registration in registrations.ForEndpoint(endpoint))
        {
            if (!context.IsGeneratedCode)
            {
                AnalyzeDuplicateAuthorization(context, registrations, registration, groupAuthorization, reportedDuplicates);
            }

            foreach (var call in registration.Conventions)
            {
                AddMetadataContracts(registrations, call, endpoint, components);
            }

            if (registration.HandlerMethod is { } handler)
            {
                if (!HttpSymbols.Same(handler.ContainingType, endpoint))
                {
                    externalHandlers.Add(handler);
                }

                AddContracts(handler.Parameters.Where(parameter => !services.IsService(parameter)).Select(parameter => parameter.Type), components.Inputs, endpoint);
                var payloads = resultPayloads.ForHandler(handler, registration.Handler).ToArray();
                AddContracts(payloads.Select(payload => payload.Type).OfType<ITypeSymbol>().Prepend(handler.ReturnType), components.Outputs, endpoint);
                AnalyzeRegistrationPagination(context, symbols, registrations, registration, handler, payloads);
            }
        }

        AddDeclaredInputs(services, endpoint, components.Inputs);
        foreach (var call in externalHandlers.SelectMany(method => HttpOperations.Invocations(method, context.Compilation, context.CancellationToken)))
        {
            AddMapper(symbols, endpoint, call.TargetMethod.ContainingType, components.Mappers);
        }
    }

    private static void AnalyzeRegistrationPagination(SymbolAnalysisContext context, HttpSymbols symbols, HttpRegistrations registrations,
        HttpRegistrations.Registration registration, IMethodSymbol handler, HttpResultPayloads.Payload[] payloads)
    {
        if (!context.IsGeneratedCode)
        {
            var produces = registration.Conventions.Where(call => registrations.IsMetadata(call, HttpMemberNames.Produces));
            HttpPagination.Analyze(context, symbols, registration, handler, produces, payloads);
        }
    }
}
