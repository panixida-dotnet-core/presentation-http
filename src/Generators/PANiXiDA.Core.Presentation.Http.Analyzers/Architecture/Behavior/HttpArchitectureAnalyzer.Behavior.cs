using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers;

public sealed partial class HttpArchitectureAnalyzer
{
    private static void AnalyzeCreatedRoute(SymbolAnalysisContext context, HttpSymbols symbols, IInvocationOperation call)
    {
        var name = call.TargetMethod.Name;
        if (name == HttpMemberNames.CreatedAtRoute && (HttpOperations.IsDeclaredBy(call, symbols.TypedResults) || HttpOperations.IsDeclaredBy(call, symbols.Results)))
        {
            var argument = HttpOperations.Argument(call, HttpMemberNames.RouteNameParameter)!;
            if (HttpOperations.Unwrap(argument.Value) is not IPropertyReferenceOperation property
                || HttpOperations.Unwrap(property.Instance) is not IObjectCreationOperation creation
                || creation.Type is not INamedTypeSymbol target || !HttpSymbols.IsConcrete(target)
                || !target.Name.EndsWith(HttpConventions.EndpointSuffix, StringComparison.Ordinal)
                || !HttpSymbols.Same(property.Property, HttpSymbols.ContractProperty(target, symbols.Endpoint, HttpMemberNames.Name)))
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.CreatedRoute,
                    argument.IsImplicit ? call.Syntax.GetLocation() : argument.Value.Syntax.GetLocation()));
            }
        }
    }
}
