using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Presentation.Http.Generators.Endpoints;

public sealed partial class EndpointRegistrationGenerator
{
    private const string DiagnosticCategory = "EndpointRegistration";

    private static readonly DiagnosticDescriptor UnsupportedType = new(
        "PANHTTPSG001",
        "Endpoint registration requires accessible closed types",
        "Endpoint or group '{0}' must be a non-generic type accessible from generated code; private, protected and file-local types are not supported",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor AmbiguousConstructor = new(
        "PANHTTPSG002",
        "Endpoint activation requires an unambiguous constructor",
        "Endpoint or group '{0}' must have one public constructor or exactly one public constructor marked with ActivatorUtilitiesConstructorAttribute",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor UnsupportedConstructor = new(
        "PANHTTPSG003",
        "Endpoint constructor cannot be generated",
        "Constructor of '{0}' must have accessible by-value parameter types and initialize required members; keyed service keys must be compile-time constants",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor ExternalGroup = new(
        "PANHTTPSG004",
        "Endpoint and group must share an assembly",
        "Endpoint '{0}' and group '{1}' must be declared in the same assembly",
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);
}
