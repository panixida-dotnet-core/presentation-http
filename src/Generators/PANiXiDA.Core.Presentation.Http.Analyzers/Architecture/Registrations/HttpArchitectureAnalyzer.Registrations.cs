using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Contracts;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Pagination;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Registrations;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static void AnalyzeRegistrations(SymbolAnalysisContext context, HttpSymbols symbols, HttpHandlerServices services,
        INamedTypeSymbol endpoint, INamedTypeSymbol? group)
    {
        var registrations = new HttpRegistrations(symbols, context.CancellationToken);
        var resultPayloads = new HttpResultPayloads(symbols, context.CancellationToken);
        var groupAuthorization = group is null ? [] : registrations.GroupAuthorization(group).ToArray();
        var inputs = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var outputs = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var methods = new HashSet<IMethodSymbol>(endpoint.GetMembers().OfType<IMethodSymbol>(), SymbolEqualityComparer.Default);
        var reportedDuplicates = new HashSet<TextSpan>();

        foreach (var registration in registrations.ForEndpoint(endpoint))
        {
            AnalyzeAuthorization(context, registrations, registration, groupAuthorization, reportedDuplicates);
            var accepts = registration.Conventions.Where(call => registrations.IsMetadata(call, HttpMemberNames.Accepts));
            var produces = registration.Conventions.Where(call => registrations.IsMetadata(call, HttpMemberNames.Produces)).ToArray();
            AddContracts(accepts.SelectMany(call => HttpRouteMetadata.ContractTypes(call, HttpRouteMetadata.RequestTypeArgument)), inputs, endpoint);
            AddContracts(produces.SelectMany(call => HttpRouteMetadata.ContractTypes(call, HttpMemberNames.ResponseTypeParameter)), outputs, endpoint);

            if (registration.HandlerMethod is { } handler)
            {
                methods.Add(handler);
                AddContracts(handler.Parameters.Where(parameter => !services.IsService(parameter)).Select(parameter => parameter.Type), inputs, endpoint);
                var payloads = resultPayloads.ForHandler(handler, registration.Handler).ToArray();
                AddContracts(payloads.Select(payload => payload.Type).OfType<ITypeSymbol>().Prepend(handler.ReturnType), outputs, endpoint);
                HttpPagination.Analyze(context, symbols, registration, handler, produces, payloads);
            }
        }

        var mappers = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        var visited = new HashSet<(SyntaxTree, TextSpan)>();
        var calls = methods.SelectMany(method => HttpOperations.Invocations(method, context.Compilation, context.CancellationToken));
        foreach (var call in calls.Where(call => visited.Add((call.Syntax.SyntaxTree, call.Syntax.Span))))
        {
            var owner = call.TargetMethod.ContainingType;
            if (HttpSymbols.Same(owner.ContainingAssembly, endpoint.ContainingAssembly)
                && (symbols.IsMapper(owner) || owner.Name.EndsWith(HttpConventions.MapperSuffix, StringComparison.Ordinal)))
            {
                mappers.Add(owner);
            }

            AnalyzeBehavior(context, symbols, endpoint, call);
        }

        AnalyzeSuffixes(context, inputs, HttpRules.RequestSuffix, HttpConventions.RequestSuffix);
        AnalyzeSuffixes(context, outputs, HttpRules.ResponseSuffix, HttpConventions.ResponseSuffix);
        foreach (var component in inputs.Concat(outputs).Concat(mappers).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
        {
            AnalyzeColocation(context, endpoint, component);
        }
    }
}
