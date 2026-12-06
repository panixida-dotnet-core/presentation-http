using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Simplification;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private const string EmptyConstructorCall = "()";
    private const string ObjectCreationPrefix = "new ";
    private const string WithName = "WithName";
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

        var containingType = model.GetEnclosingSymbol(invocation.SpanStart, cancellationToken)?.ContainingType;
        var destination = FindRouteDestination(symbols, name, cancellationToken);
        if (destination is null || containingType is null || !CanConstruct(destination, containingType, symbols, cancellationToken))
        {
            return null;
        }

        var expression = SyntaxFactory.ParseExpression(ObjectCreationPrefix + destination.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + EmptyConstructorCall + HttpMetadataNames.NamespaceSeparator + HttpMemberNames.Name)
            .WithTriviaFrom(argument.Expression).WithAdditionalAnnotations(Simplifier.Annotation, Simplifier.AddImportsAnnotation);
        var symbol = model.GetSpeculativeSymbolInfo(argument.Expression.SpanStart, expression, SpeculativeBindingOption.BindAsExpression).Symbol;
        if (!HttpSymbols.Same(symbol, HttpSymbols.ContractProperty(destination, symbols.Endpoint, HttpMemberNames.Name)))
        {
            return null;
        }

        var updated = argument.WithExpression(expression);
        if (updated.NameColon is null)
        {
            updated = updated.WithNameColon(SyntaxFactory.NameColon(HttpMemberNames.RouteNameParameter));
        }

        return Replace(document, argument, updated, cancellationToken);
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
            var nameKnown = HttpMetadata.TryGetString(symbols.Compilation, property, cancellationToken, out var name, out _);
            foreach (var registration in registrations.ForEndpoint(endpoint))
            {
                if (!TryGetRegistrationName(registrations, registration, nameKnown, name, out var registeredName))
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
        var explicitNames = registration.Conventions.Where(convention => registrations.IsMetadata(convention, WithName)).ToArray();
        if (explicitNames.Length == 0)
        {
            registeredName = name;
            return nameKnown;
        }

        if (explicitNames.Length == 1
            && HttpOperations.Argument(explicitNames[0], EndpointNameArgument)?.Value.ConstantValue is { HasValue: true } constant)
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

    private static bool CanConstruct(INamedTypeSymbol type, INamedTypeSymbol within, HttpSymbols symbols, CancellationToken cancellationToken)
    {
        if (type.Arity != 0 || type.IsFileLocal || !type.Name.EndsWith(HttpConventions.EndpointSuffix, StringComparison.Ordinal)
            || !symbols.Compilation.IsSymbolAccessibleWithin(type, within)
            || type.BaseType?.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType)
            || !type.StaticConstructors.IsEmpty
            || !type.InstanceConstructors.Any(constructor => constructor.IsImplicitlyDeclared && constructor.Parameters.Length == 0
                && symbols.Compilation.IsSymbolAccessibleWithin(constructor, within))
            || type.GetMembers().Any(member => member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }))
        {
            return false;
        }

        foreach (var part in type.DeclaringSyntaxReferences)
        {
            var syntax = part.GetSyntax(cancellationToken);
            var model = symbols.Compilation.GetSemanticModel(part.SyntaxTree);
            if (syntax.ChildNodes().OfType<MemberDeclarationSyntax>().SelectMany(member => member switch
                {
                    PropertyDeclarationSyntax { Initializer.Value: { } value } => [value],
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
