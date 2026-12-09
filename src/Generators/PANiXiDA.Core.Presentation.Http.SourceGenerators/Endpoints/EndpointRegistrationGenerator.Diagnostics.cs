using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.SourceGenerators.Endpoints;

public sealed partial class EndpointRegistrationGenerator
{
    private const string UnsupportedTypeTitle = "Endpoint registration requires accessible closed types";
    private const string UnsupportedTypeMessage = "Endpoint or group '{0}' must be a non-generic type accessible from generated code; private, protected and file-local types are not supported";

    private const string AmbiguousConstructorTitle = "Endpoint activation requires an unambiguous constructor";
    private const string AmbiguousConstructorMessage = "Endpoint or group '{0}' must have one public constructor or exactly one public constructor marked with ActivatorUtilitiesConstructorAttribute";

    private const string UnsupportedConstructorTitle = "Endpoint constructor cannot be generated";
    private const string UnsupportedConstructorMessage = "Constructor of '{0}' must have accessible by-value parameter types and initialize required members; keyed service keys must be compile-time constants";

    private const string ExternalGroupTitle = "Endpoint and group must share an assembly";
    private const string ExternalGroupMessage = "Endpoint '{0}' and group '{1}' must be declared in the same assembly";

    private static readonly DiagnosticDescriptor UnsupportedType = new(
        HttpDiagnosticIds.UnsupportedRegistrationType,
        UnsupportedTypeTitle,
        UnsupportedTypeMessage,
        HttpConventions.DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor AmbiguousConstructor = new(
        HttpDiagnosticIds.AmbiguousRegistrationConstructor,
        AmbiguousConstructorTitle,
        AmbiguousConstructorMessage,
        HttpConventions.DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor UnsupportedConstructor = new(
        HttpDiagnosticIds.UnsupportedRegistrationConstructor,
        UnsupportedConstructorTitle,
        UnsupportedConstructorMessage,
        HttpConventions.DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor ExternalGroup = new(
        HttpDiagnosticIds.ExternalRegistrationGroup,
        ExternalGroupTitle,
        ExternalGroupMessage,
        HttpConventions.DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);
}
