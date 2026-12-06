using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Shared;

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

        foreach (var registration in registrations.ForEndpoint(endpoint))
        {
            AnalyzeAuthorization(context, registrations, registration, groupAuthorization);
            var accepts = registration.Conventions.Where(call => registrations.IsMetadata(call, "Accepts"));
            var produces = registration.Conventions.Where(call => registrations.IsMetadata(call, "Produces")).ToArray();
            AddContracts(accepts.SelectMany(MetadataTypes), inputs, endpoint);
            AddContracts(produces.SelectMany(MetadataTypes), outputs, endpoint);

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
                && (symbols.IsMapper(owner) || owner.Name.EndsWith("Mapper", StringComparison.Ordinal)))
            {
                mappers.Add(owner);
            }

            AnalyzeBehavior(context, symbols, endpoint, call);
        }

        AnalyzeSuffixes(context, inputs, HttpRules.RequestSuffix, "Request");
        AnalyzeSuffixes(context, outputs, HttpRules.ResponseSuffix, "Response");
        foreach (var component in inputs.Concat(outputs).Concat(mappers).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default))
        {
            AnalyzeColocation(context, endpoint, component);
        }
    }

    private static IEnumerable<ITypeSymbol> MetadataTypes(IInvocationOperation call)
    {
        foreach (var type in call.TargetMethod.TypeArguments)
        {
            yield return type;
        }

        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter?.Name is "requestType" or "responseType"
                && HttpOperations.Unwrap(argument.Value) is ITypeOfOperation typeOf)
            {
                yield return typeOf.TypeOperand;
            }
        }
    }

    private static void AddContracts(IEnumerable<ITypeSymbol> types, HashSet<INamedTypeSymbol> contracts, INamedTypeSymbol endpoint)
    {
        foreach (var type in types)
        {
            if (type is IArrayTypeSymbol array)
            {
                AddContracts([array.ElementType], contracts, endpoint);
            }

            if (type is not INamedTypeSymbol named)
            {
                continue;
            }

            if (HttpSymbols.Same(named.ContainingAssembly, endpoint.ContainingAssembly)
                && named.TypeKind is TypeKind.Class or TypeKind.Struct
                && named.Locations.Any(location => location.IsInSource))
            {
                contracts.Add(named.OriginalDefinition);
            }

            AddContracts(named.TypeArguments, contracts, endpoint);
        }
    }

    private static void AnalyzeSuffixes(SymbolAnalysisContext context, IEnumerable<INamedTypeSymbol> types,
        DiagnosticDescriptor rule, string suffix)
    {
        foreach (var type in types.Where(type => !type.Name.EndsWith(suffix, StringComparison.Ordinal)))
        {
            context.ReportDiagnostic(Diagnostic.Create(rule, type.Locations.First(location => location.IsInSource), type.Name));
        }
    }

    private static void AnalyzeColocation(SymbolAnalysisContext context, INamedTypeSymbol endpoint, INamedTypeSymbol component)
    {
        var folders = endpoint.DeclaringSyntaxReferences.Where(part => !IsGeneratedPath(part.SyntaxTree.FilePath))
            .Select(part => HttpConventions.Directory(part.SyntaxTree.FilePath)).ToArray();
        var sameNamespace = HttpSymbols.Same(endpoint.ContainingNamespace, component.ContainingNamespace);
        var parts = component.DeclaringSyntaxReferences.Where(part => !IsGeneratedPath(part.SyntaxTree.FilePath)).ToArray();
        foreach (var part in parts)
        {
            var sharesFolder = folders.Contains(HttpConventions.Directory(part.SyntaxTree.FilePath), StringComparer.OrdinalIgnoreCase);
            if (!sharesFolder || !sameNamespace)
            {
                var target = sharesFolder ? endpoint.ContainingNamespace.ToDisplayString() : string.Empty;
                var syntax = part.GetSyntax(context.CancellationToken);
                var location = syntax is BaseTypeDeclarationSyntax declaration ? declaration.Identifier.GetLocation() : syntax.GetLocation();
                ReportTarget(context, HttpRules.Colocation, location, target, component.Name, endpoint.Name);
            }
        }
    }

    private static void AnalyzeBehavior(SymbolAnalysisContext context, HttpSymbols symbols, INamedTypeSymbol endpoint, IInvocationOperation call)
    {
        var name = call.TargetMethod.Name;
        if (name == "CreatedAtRoute" && (HttpOperations.IsDeclaredBy(call, symbols.TypedResults) || HttpOperations.IsDeclaredBy(call, symbols.Results)))
        {
            var argument = HttpOperations.Argument(call, "routeName");
            if (HttpOperations.Unwrap(argument?.Value) is not IPropertyReferenceOperation property
                || HttpOperations.Unwrap(property.Instance) is not IObjectCreationOperation creation
                || creation.Type is not INamedTypeSymbol target || !HttpSymbols.IsConcrete(target)
                || !target.Name.EndsWith("Endpoint", StringComparison.Ordinal)
                || !HttpSymbols.Same(property.Property, HttpSymbols.ContractProperty(target, symbols.Endpoint, "Name")))
            {
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.CreatedRoute,
                    argument is { IsImplicit: false } ? argument.Value.Syntax.GetLocation() : call.Syntax.GetLocation()));
            }
        }

        if (name is "SendAsync" or "QueryAsync" && HttpOperations.IsDeclaredBy(call, symbols.Mediator)
            && call.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0) is { } message
            && (HttpOperations.Unwrap(message.Value) is not IInvocationOperation mapped
                || !HttpSymbols.IsMapperMethod(mapped.TargetMethod, endpoint)))
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.MediatorMapping, message.Value.Syntax.GetLocation(), name));
        }
    }

    private static void AnalyzeAuthorization(SymbolAnalysisContext context, HttpRegistrations registrations,
        HttpRegistrations.Registration registration, IInvocationOperation[][] groupAuthorization)
    {
        var local = registration.Conventions.Where(registrations.IsAuthorization).OrderBy(call => call.Syntax.Span.End).ToArray();
        if (local.Length == 0 && registration.GroupAuthorization.Length == 0 && (groupAuthorization.Length == 0 || groupAuthorization.Any(calls => calls.Length == 0)))
        {
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.Authorization, registration.Call.Syntax.GetLocation()));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var call in local)
        {
            var key = HttpAuthorization.Declaration(call);
            if (key is not null && (!seen.Add(key) || registration.GroupAuthorization.Any(declaration => HttpAuthorization.Declaration(declaration) == key)
                || groupAuthorization.Length > 0
                && groupAuthorization.All(calls => calls.Any(declaration => HttpAuthorization.Declaration(declaration) == key))))
            {
                var properties = HttpAuthorization.CanRemove(call)
                    ? ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticIds.Fix, "true")
                    : null;
                var location = call.Syntax is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
                    ? access.Name.GetLocation() : call.Syntax.GetLocation();
                context.ReportDiagnostic(Diagnostic.Create(HttpRules.DuplicateAuthorization, location, properties, call.TargetMethod.Name));
            }
        }
    }
}
