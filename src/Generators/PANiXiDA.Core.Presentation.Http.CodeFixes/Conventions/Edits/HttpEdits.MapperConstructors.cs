using System.Reflection;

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
    private static Solution? ReplaceEquivalentConstructor(Document document, SemanticModel model, IObjectCreationOperation creation,
        INamedTypeSymbol endpoint, CancellationToken cancellationToken)
    {
        if (creation.Initializer is not null || creation.Constructor is null
            || creation.Syntax is not BaseObjectCreationExpressionSyntax { ArgumentList: not null }
            || creation.Arguments.Any(value => value.IsImplicit || value.Parameter?.RefKind != RefKind.None)
            || HasSignificantTrivia(creation.Syntax))
        {
            return null;
        }

        var matches = endpoint.ContainingNamespace.GetTypeMembers()
            .SelectMany(type => type.GetMembers().OfType<IMethodSymbol>())
            .Where(method => method.IsStatic && method.Arity == 0 && HttpSymbols.IsMapperMethod(method, endpoint)
                && HttpSymbols.Same(method.ReturnType, creation.Type) && model.Compilation.IsSymbolAccessibleWithin(method, endpoint))
            .Select(method => ArgumentsForEquivalentMapper(method, creation, model.Compilation, cancellationToken))
            .OfType<MapperCall>();
        var match = HttpSymbols.SingleOrDefaultIfUnique(matches);
        if (match is null)
        {
            return null;
        }

        var mapper = match.Method;
        var expression = SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression(mapper.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + HttpMetadataNames.NamespaceSeparator + mapper.Name)
                .WithAdditionalAnnotations(Simplifier.Annotation),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(match.Arguments)));
        if (!HttpSymbols.Same(model.GetSpeculativeSymbolInfo(creation.Syntax.SpanStart, expression, SpeculativeBindingOption.BindAsExpression).Symbol, mapper))
        {
            return null;
        }

        return Replace(document, creation.Syntax, expression, cancellationToken);
    }

    private static MapperCall? ArgumentsForEquivalentMapper(IMethodSymbol mapper, IObjectCreationOperation actual,
        Compilation compilation, CancellationToken cancellationToken)
    {
        var implementation = mapper.PartialImplementationPart ?? mapper;
        if (!mapper.ContainingType.StaticConstructors.IsEmpty
            || (implementation.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0)
        {
            return null;
        }

        foreach (var reference in mapper.DeclaringSyntaxReferences.Concat(mapper.PartialImplementationPart?.DeclaringSyntaxReferences ?? []))
        {
            if (reference.GetSyntax(cancellationToken) is not MethodDeclarationSyntax syntax)
            {
                continue;
            }

            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            var value = ConstructorExpression(syntax, model, cancellationToken);
            if (value is not null && model.GetOperation(value, cancellationToken) is IObjectCreationOperation { Initializer: null } mapped
                && HttpSymbols.Same(mapped.Constructor, actual.Constructor) && mapped.Arguments.Length == actual.Arguments.Length
                && mapped.Arguments.All(argument => !argument.IsImplicit))
            {
                var arguments = ForwardedArguments(mapper, actual, mapped) ?? MemberArguments(mapper, actual, mapped);
                if (arguments is not null)
                {
                    return new MapperCall(mapper, arguments);
                }
            }
        }

        return null;
    }

    private static ExpressionSyntax? ConstructorExpression(MethodDeclarationSyntax syntax, SemanticModel model, CancellationToken cancellationToken)
    {
        if (syntax.ExpressionBody is { } expression)
        {
            return expression.Expression;
        }

        if (syntax.Body is not { } body)
        {
            return null;
        }

        if (body.Statements.Count == 1 && body.Statements[0] is ReturnStatementSyntax returned)
        {
            return returned.Expression;
        }

        if (body.Statements.Count == 2 && body.Statements[0] is LocalDeclarationStatementSyntax { UsingKeyword.RawKind: 0, Declaration.Variables.Count: 1 } declaration
            && declaration.Declaration.Variables[0] is { Initializer.Value: { } value } variable
            && body.Statements[1] is ReturnStatementSyntax { Expression: IdentifierNameSyntax name }
            && HttpSymbols.Same(model.GetDeclaredSymbol(variable, cancellationToken), model.GetSymbolInfo(name, cancellationToken).Symbol)
            && model.GetConversion(value, cancellationToken).IsIdentity && model.GetConversion(name, cancellationToken).IsIdentity)
        {
            return value;
        }

        return null;
    }
}
