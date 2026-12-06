using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Presentation.Http.Generators.Endpoints;

public sealed partial class EndpointRegistrationGenerator
{
    private const string UnsupportedTypeId = "PANHTTPSG001";
    private const string UnsupportedTypeTitle = "Endpoint registration requires accessible closed types";
    private const string UnsupportedTypeMessage = "Endpoint or group '{0}' must be a non-generic type accessible from generated code; private, protected and file-local types are not supported";

    private const string AmbiguousConstructorId = "PANHTTPSG002";
    private const string AmbiguousConstructorTitle = "Endpoint activation requires an unambiguous constructor";
    private const string AmbiguousConstructorMessage = "Endpoint or group '{0}' must have one public constructor or exactly one public constructor marked with ActivatorUtilitiesConstructorAttribute";

    private const string UnsupportedConstructorId = "PANHTTPSG003";
    private const string UnsupportedConstructorTitle = "Endpoint constructor cannot be generated";
    private const string UnsupportedConstructorMessage = "Constructor of '{0}' must have accessible by-value parameter types and initialize required members; keyed service keys must be compile-time constants";

    private const string ExternalGroupId = "PANHTTPSG004";
    private const string ExternalGroupTitle = "Endpoint and group must share an assembly";
    private const string ExternalGroupMessage = "Endpoint '{0}' and group '{1}' must be declared in the same assembly";

    private const string DiagnosticCategory = "EndpointRegistration";

    private static readonly DiagnosticDescriptor UnsupportedType = new(
        UnsupportedTypeId,
        UnsupportedTypeTitle,
        UnsupportedTypeMessage,
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor AmbiguousConstructor = new(
        AmbiguousConstructorId,
        AmbiguousConstructorTitle,
        AmbiguousConstructorMessage,
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor UnsupportedConstructor = new(
        UnsupportedConstructorId,
        UnsupportedConstructorTitle,
        UnsupportedConstructorMessage,
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);

    private static readonly DiagnosticDescriptor ExternalGroup = new(
        ExternalGroupId,
        ExternalGroupTitle,
        ExternalGroupMessage,
        DiagnosticCategory,
        DiagnosticSeverity.Error,
        true);
}
