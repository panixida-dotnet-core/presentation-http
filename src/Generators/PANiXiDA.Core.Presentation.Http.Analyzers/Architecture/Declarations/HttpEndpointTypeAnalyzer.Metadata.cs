using System.Collections.Immutable;
using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzer
{
    private const string StrictMetadataOption = "panixida_http.strict_metadata";
    private const string StrictMetadataFormat = "a public instance property with a statically known string value";
    private const string RouteSegmentPattern = @"^[a-z][a-z0-9]*(?:-[a-z0-9]+)*$";
    private const string RouteParameterPattern = @"^\{[a-z][a-z0-9]*(?::[a-z][a-z0-9]*)?\}$";
    private const string NamePattern = @"^[A-Z][A-Za-z0-9]*$";
    private const string SummaryPattern = @"^[A-Z][A-Za-z0-9]*(?: [A-Za-z0-9]+)*$";
    private const string RouteFormat = "a lowercase kebab-case route with lowercase parameter names";
    private const string NameFormat = "one PascalCase identifier";
    private const string SummaryFormat = "sentence case with single spaces";

    private static readonly TimeSpan s_matchTimeout = TimeSpan.FromSeconds(1);
    private static readonly Regex s_routeSegment = new(RouteSegmentPattern, RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_routeParameter = new(RouteParameterPattern, RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_name = new(NamePattern, RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly Regex s_summary = new(SummaryPattern, RegexOptions.CultureInvariant, s_matchTimeout);
    private static readonly string[] s_groupProperties = [HttpMemberNames.ApiVersion, HttpMemberNames.Name, HttpMemberNames.Route];

    private static void AnalyzeGroupProperties(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
        ImmutableDictionary<string, string?> properties)
    {
        foreach (var name in s_groupProperties)
        {
            var property = HttpPublicProperties.Find(type, name);
            if (HttpPublicProperties.IsGetOnly(type, property))
            {
                continue;
            }

            var declared = HttpSymbols.Same(property?.ContainingType, type) ? property!.Locations[0] : location;
            var diagnosticProperties = HttpConventions.IsGeneratedPath(declared.SourceTree!.FilePath) ? s_generatedProperties : properties;
            context.ReportDiagnostic(Diagnostic.Create(HttpRules.GroupProperty, declared, diagnosticProperties, type.Name, name));
        }
    }

    private static void AnalyzeMetadata(SymbolAnalysisContext context, INamedTypeSymbol type, INamedTypeSymbol? contract,
        Location location, bool includeSummary)
    {
        var options = context.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
        var strict = type.TypeKind == TypeKind.Class
            && options.TryGetValue(StrictMetadataOption, out var configured) && bool.TryParse(configured, out var enabled) && enabled;

        Check(HttpMemberNames.Route, RouteFormat, value =>
            !string.IsNullOrWhiteSpace(value) && value.Split(['/'], StringSplitOptions.RemoveEmptyEntries)
                .All(segment => s_routeSegment.IsMatch(segment) || s_routeParameter.IsMatch(segment)));
        Check(HttpMemberNames.Name, NameFormat, value => s_name.IsMatch(value));
        if (includeSummary)
        {
            Check(HttpMemberNames.Summary, SummaryFormat, value => s_summary.IsMatch(value));
        }

        void Check(string name, string format, Func<string, bool> valid)
        {
            var property = HttpPublicProperties.Find(type, name);
            if (strict)
            {
                var constant = HttpStrictMetadata.ConstantString(context.Compilation, property, context.CancellationToken);
                if (constant is null)
                {
                    context.ReportDiagnostic(Diagnostic.Create(HttpRules.MetadataFormat, location, type.Name, name, StrictMetadataFormat));
                    return;
                }

                CheckFormat(property, constant);
                return;
            }

            property ??= HttpSymbols.ContractProperty(type, contract, name);
            CheckFormat(property, KnownValue(context, property?.PartialImplementationPart ?? property));

            void CheckFormat(IPropertySymbol? candidate, (string? Value, Location Location)? known)
            {
                if (known is { } metadata && !valid(metadata.Value ?? string.Empty))
                {
                    var diagnosticLocation = HttpSymbols.Same(candidate!.ContainingType, type) ? metadata.Location : location;
                    context.ReportDiagnostic(Diagnostic.Create(HttpRules.MetadataFormat, diagnosticLocation, type.Name, name, format));
                }
            }
        }
    }

    private static (string? Value, Location Location)? KnownValue(SymbolAnalysisContext context, IPropertySymbol? property)
    {
        if (property?.DeclaringSyntaxReferences.FirstOrDefault() is not { } declaration
            || !context.Compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return null;
        }

        return HttpMetadata.ConstantString(context.Compilation, property, context.CancellationToken)
            ?? DefaultMetadataValue(property, declaration.GetSyntax(context.CancellationToken));
    }

    private static (string? Value, Location Location)? DefaultMetadataValue(IPropertySymbol property, SyntaxNode syntax) =>
        syntax is PropertyDeclarationSyntax { Initializer: null, AccessorList.Accessors.Count: 1 } declaration
            && declaration.AccessorList.Accessors[0] is { RawKind: (int)SyntaxKind.GetAccessorDeclaration, Body: null, ExpressionBody: null }
            && property.GetMethod is { IsAbstract: false, IsExtern: false }
            && property.ContainingType.InstanceConstructors.All(constructor => constructor.IsImplicitlyDeclared)
            ? (null, syntax.GetLocation())
            : null;
}
