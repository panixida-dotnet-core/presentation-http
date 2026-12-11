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

    private static Solution? UseRouteName(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var symbols = new HttpSymbols(model.Compilation);
        var invocation = node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (invocation is null || model.GetOperation(invocation, cancellationToken) is not IInvocationOperation call
            || HttpCreatedRoutes.RouteNameArgument(call) is not { IsImplicit: false, Syntax: ArgumentSyntax argument } route)
        {
            return null;
        }

        if (argument.NameColon is null && HttpCreatedRoutes.IsEndpointName(route.Value, symbols.Endpoint))
        {
            var named = NameRouteArgument(argument);
            return EditIfBound(model, invocation.SpanStart, invocation.ReplaceNode(argument, named), call.TargetMethod,
                () => Replace(document, argument, named, cancellationToken));
        }

        if (route.Value.ConstantValue is not { HasValue: true, Value: string name } || HasSignificantTrivia(argument.Expression))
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
            updated = NameRouteArgument(updated);
        }

        var property = HttpSymbols.ContractProperty(destination, symbols.Endpoint, HttpMemberNames.Name);
        return EditIfBound(model, argument.Expression.SpanStart, expression, property,
            () => Replace(document, argument, updated, cancellationToken));
    }

    private static ArgumentSyntax NameRouteArgument(ArgumentSyntax argument) =>
        argument.WithNameColon(SyntaxFactory.NameColon(HttpMemberNames.RouteNameParameter));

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
                if (!TryGetRegistrationName(registrations, registration, symbols, metadata, out var registeredName))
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
