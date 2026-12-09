using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Simplification;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Metadata;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private const string EmptyConstructorCall = "()";
    private const string ObjectCreationPrefix = "new ";
    private const string EndpointNameArgument = "endpointName";

    private static Solution? UseRouteName(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var symbols = new HttpSymbols(model.Compilation);
        var invocation = node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (invocation is null || model.GetOperation(invocation, cancellationToken) is not IInvocationOperation call
            || call.TargetMethod.Name != HttpMemberNames.CreatedAtRoute
            || !(HttpOperations.IsDeclaredBy(call, symbols.TypedResults) || HttpOperations.IsDeclaredBy(call, symbols.Results))
            || HttpOperations.Argument(call, HttpMemberNames.RouteNameParameter) is not { IsImplicit: false, Syntax: ArgumentSyntax argument } route
            || route.Value.ConstantValue is not { HasValue: true, Value: string name } || HasSignificantTrivia(argument.Expression))
        {
            return null;
        }

        var destination = FindRouteDestination(symbols, name, cancellationToken);
        if (destination is null || !CanConstruct(destination, symbols.Compilation, cancellationToken))
        {
            return null;
        }

        var expression = SyntaxFactory.ParseExpression(ObjectCreationPrefix + destination.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + EmptyConstructorCall + HttpMetadataNames.NamespaceSeparator + HttpMemberNames.Name)
            .WithTriviaFrom(argument.Expression).WithAdditionalAnnotations(Simplifier.Annotation, Simplifier.AddImportsAnnotation);
        var updated = argument.WithExpression(expression);
        if (updated.NameColon is null)
        {
            updated = updated.WithNameColon(SyntaxFactory.NameColon(HttpMemberNames.RouteNameParameter));
        }

        var property = HttpSymbols.ContractProperty(destination, symbols.Endpoint, HttpMemberNames.Name);
        return EditIfBound(model, argument.Expression.SpanStart, expression, property,
            () => Replace(document, argument, updated, cancellationToken));
    }

    private static INamedTypeSymbol? FindRouteDestination(HttpSymbols symbols, string routeName, CancellationToken cancellationToken)
    {
        var registrations = new HttpRegistrations(symbols, cancellationToken);
        var endpoints = Types(symbols.Compilation.Assembly.GlobalNamespace)
            .Where(type => HttpSymbols.IsConcrete(type) && HttpSymbols.Implements(type, symbols.Endpoint));
        INamedTypeSymbol? destination = null;
        foreach (var endpoint in endpoints)
        {
            var property = HttpSymbols.ContractProperty(endpoint, symbols.Endpoint, HttpMemberNames.Name);
            var metadata = HttpMetadata.ConstantString(symbols.Compilation, property, cancellationToken);
            var name = metadata?.Value;
            foreach (var registration in registrations.ForEndpoint(endpoint))
            {
                if (!TryGetRegistrationName(registrations, registration, metadata.HasValue, name, out var registeredName))
                {
                    return null;
                }

                if (registeredName != routeName)
                {
                    continue;
                }

                if (destination is not null || name != routeName)
                {
                    return null;
                }

                destination = endpoint;
            }
        }

        return destination;
    }

    private static bool TryGetRegistrationName(HttpRegistrations registrations, HttpRegistrations.Registration registration,
        bool nameKnown, string? name, out string? registeredName)
    {
        var explicitNames = registration.Conventions.Where(convention => registrations.IsMetadata(convention, HttpMemberNames.WithName)).ToArray();
        if (explicitNames.Length == 0)
        {
            registeredName = name;
            return nameKnown;
        }

        if (explicitNames.Length == 1
            && HttpOperations.Argument(explicitNames[0], EndpointNameArgument)!.Value.ConstantValue is { HasValue: true } constant)
        {
            registeredName = constant.Value as string;
            return true;
        }

        registeredName = null;
        return false;
    }

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns)
    {
        return ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(Types));
    }

    private static bool CanConstruct(INamedTypeSymbol type, Compilation compilation, CancellationToken cancellationToken)
    {
        if (type.Arity != 0 || type.IsFileLocal || !type.Name.EndsWith(HttpConventions.EndpointSuffix, StringComparison.Ordinal)
            || type.BaseType!.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType)
            || !type.StaticConstructors.IsEmpty
            || !type.InstanceConstructors.Any(constructor => constructor is { IsImplicitlyDeclared: true, Parameters.Length: 0 })
            || type.GetMembers().Any(member => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
        {
            return false;
        }

        foreach (var part in type.DeclaringSyntaxReferences)
        {
            var syntax = part.GetSyntax(cancellationToken);
            var model = compilation.GetSemanticModel(part.SyntaxTree);
            if (syntax.ChildNodes().OfType<MemberDeclarationSyntax>().SelectMany(member => member switch
                {
                    PropertyDeclarationSyntax { Initializer: { } initializer } => [initializer.Value],
                    FieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => variable.Initializer?.Value).OfType<ExpressionSyntax>(),
                    EventFieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => variable.Initializer?.Value).OfType<ExpressionSyntax>(),
                    _ => []
                }).Any(expression => !model.GetConstantValue(expression, cancellationToken).HasValue
                    || model.GetConversion(expression, cancellationToken).IsUserDefined))
            {
                return false;
            }
        }

        return true;
    }
}
