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
    private static Solution? RemoveAuthorization(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var syntax = node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        var symbols = new HttpSymbols(model.Compilation);
        if (syntax is null || syntax.ContainsDirectives || model.GetOperation(syntax, cancellationToken) is not IInvocationOperation call
            || !new HttpRegistrations(symbols, cancellationToken).IsAuthorization(call) || !HttpAuthorization.CanRemove(call)
            || HttpOperations.Unwrap(HttpOperations.Receiver(call)) is not { Syntax: ExpressionSyntax receiver } source
            || !HttpSymbols.Same(call.Type, source.Type)
            || syntax.DescendantTrivia().Any(trivia => !receiver.FullSpan.Contains(trivia.Span)
                && !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia)))
        {
            return null;
        }

        if (syntax.Parent is ExpressionStatementSyntax statement && receiver is IdentifierNameSyntax)
        {
            if (statement.Parent is not BlockSyntax)
            {
                return null;
            }

            var root = syntax.SyntaxTree.GetRoot(cancellationToken);
            return document.WithSyntaxRoot(root.RemoveNode(statement, SyntaxRemoveOptions.KeepExteriorTrivia)!).Project.Solution;
        }

        if (syntax.Parent is ExpressionStatementSyntax && receiver is not InvocationExpressionSyntax)
        {
            return null;
        }

        return Replace(document, syntax, receiver, cancellationToken);
    }

    private static Solution? UseRouteName(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var symbols = new HttpSymbols(model.Compilation);
        var invocation = node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
        if (invocation is null || model.GetOperation(invocation, cancellationToken) is not IInvocationOperation call
            || call.TargetMethod.Name != "CreatedAtRoute"
            || !(HttpOperations.IsDeclaredBy(call, symbols.TypedResults) || HttpOperations.IsDeclaredBy(call, symbols.Results))
            || HttpOperations.Argument(call, "routeName") is not { IsImplicit: false, Syntax: ArgumentSyntax argument } route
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

        var expression = SyntaxFactory.ParseExpression("new " + destination.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "().Name")
            .WithTriviaFrom(argument.Expression).WithAdditionalAnnotations(Simplifier.Annotation, Simplifier.AddImportsAnnotation);
        var symbol = model.GetSpeculativeSymbolInfo(argument.Expression.SpanStart, expression, SpeculativeBindingOption.BindAsExpression).Symbol;
        if (!HttpSymbols.Same(symbol, HttpSymbols.ContractProperty(destination, symbols.Endpoint, "Name")))
        {
            return null;
        }

        var updated = argument.WithExpression(expression);
        if (updated.NameColon is null)
        {
            updated = updated.WithNameColon(SyntaxFactory.NameColon("routeName"));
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
            var property = HttpSymbols.ContractProperty(endpoint, symbols.Endpoint, "Name");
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
        var explicitNames = registration.Conventions.Where(convention => registrations.IsMetadata(convention, "WithName")).ToArray();
        if (explicitNames.Length == 0)
        {
            registeredName = name;
            return nameKnown;
        }

        if (explicitNames.Length == 1
            && HttpOperations.Argument(explicitNames[0], "endpointName")?.Value.ConstantValue is { HasValue: true } constant)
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
        if (type.Arity != 0 || type.IsFileLocal || !type.Name.EndsWith("Endpoint", StringComparison.Ordinal)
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

    private static Solution? InlineMapper(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var argument = node.FirstAncestorOrSelf<ArgumentSyntax>();
        if (argument is null || argument.Parent?.Parent is not InvocationExpressionSyntax syntax
            || model.GetOperation(syntax, cancellationToken) is not IInvocationOperation send
            || send.TargetMethod.Name is not ("SendAsync" or "QueryAsync")
            || !HttpOperations.IsDeclaredBy(send, new HttpSymbols(model.Compilation).Mediator)
            || send.Arguments.FirstOrDefault(value => value.Parameter?.Ordinal == 0
                && value.Value.Syntax.FirstAncestorOrSelf<ArgumentSyntax>() == argument) is not { } message
            || model.GetEnclosingSymbol(argument.SpanStart, cancellationToken)?.ContainingType is not { } endpoint)
        {
            return null;
        }

        return HttpOperations.Unwrap(message.Value) switch
        {
            ILocalReferenceOperation local => InlineLocal(document, model, argument, send, local, endpoint, cancellationToken),
            IObjectCreationOperation creation => ReplaceEquivalentConstructor(document, model, creation, endpoint, cancellationToken),
            _ => null
        };
    }

    private static Solution? InlineLocal(Document document, SemanticModel model, ArgumentSyntax argument, IInvocationOperation send,
        ILocalReferenceOperation local, INamedTypeSymbol endpoint, CancellationToken cancellationToken)
    {
        if (argument.Parent is not ArgumentListSyntax arguments || arguments.Arguments[0] != argument
            || HttpOperations.Unwrap(HttpOperations.LocalValue(local, cancellationToken)) is not IInvocationOperation mapper
            || !HttpSymbols.IsMapperMethod(mapper.TargetMethod, endpoint) || !HttpSymbols.Same(mapper.Type, local.Type)
            || mapper.Syntax is not ExpressionSyntax mapperExpression
            || !HasStableReceiver(HttpOperations.Unwrap(send.Instance), mapperExpression, model, cancellationToken)
            || local.Local.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken) is not VariableDeclaratorSyntax
            {
                Initializer.Value: { } initializer,
                Parent: VariableDeclarationSyntax { Variables.Count: 1, Parent: LocalDeclarationStatementSyntax { Parent: BlockSyntax block } declaration }
            }
            || declaration.UsingKeyword.RawKind != 0
            || HighLevelInvocationStatement((ExpressionSyntax)send.Syntax) is not { } statement || statement.Parent != block
            || block.Statements.IndexOf(statement) != block.Statements.IndexOf(declaration) + 1
            || declaration.DescendantTrivia().Any(trivia => !initializer.FullSpan.Contains(trivia.Span)
                && !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia))
            || block.DescendantNodes().OfType<IdentifierNameSyntax>().Count(identifier =>
                identifier.Identifier.ValueText == local.Local.Name && HttpSymbols.Same(model.GetSymbolInfo(identifier, cancellationToken).Symbol, local.Local)) != 1)
        {
            return null;
        }

        var rewritten = ((InvocationExpressionSyntax)send.Syntax).ReplaceNode(argument.Expression, initializer.WithTriviaFrom(argument.Expression));
        if (!HttpSymbols.Same(model.GetSpeculativeSymbolInfo(send.Syntax.SpanStart, rewritten, SpeculativeBindingOption.BindAsExpression).Symbol, send.TargetMethod))
        {
            return null;
        }

        var root = argument.SyntaxTree.GetRoot(cancellationToken);
        var updated = block.ReplaceNode(send.Syntax, rewritten.WithAdditionalAnnotations(Formatter.Annotation));
        updated = updated.WithStatements(updated.Statements.RemoveAt(block.Statements.IndexOf(declaration)));
        return document.WithSyntaxRoot(root.ReplaceNode(block, updated)).Project.Solution;
    }

    private static bool HasStableReceiver(IOperation? receiver, ExpressionSyntax mapper, SemanticModel model, CancellationToken cancellationToken)
    {
        if (receiver is IInstanceReferenceOperation instance)
        {
            return instance.Type?.IsReferenceType == true;
        }

        ISymbol? symbol = receiver switch
        {
            ILocalReferenceOperation { Local.RefKind: RefKind.None } local => local.Local,
            IParameterReferenceOperation { Parameter.RefKind: RefKind.None } parameter => parameter.Parameter,
            _ => null
        };
        var method = model.GetEnclosingSymbol(mapper.SpanStart, cancellationToken);
        if (symbol is null || method is null || !HttpSymbols.Same(symbol.ContainingSymbol, method))
        {
            return false;
        }

        var flow = model.AnalyzeDataFlow(mapper);
        return flow is { Succeeded: true }
            && !flow.Captured.Contains(symbol, SymbolEqualityComparer.Default)
            && !flow.WrittenInside.Contains(symbol, SymbolEqualityComparer.Default)
            && !flow.UnsafeAddressTaken.Contains(symbol, SymbolEqualityComparer.Default)
            && !method.DeclaringSyntaxReferences.SelectMany(reference => reference.GetSyntax(cancellationToken)
                .DescendantNodes().OfType<IdentifierNameSyntax>()).Any(identifier => identifier.Identifier.ValueText == symbol.Name
                    && HttpSymbols.Same(model.GetSymbolInfo(identifier, cancellationToken).Symbol, symbol)
                    && IsReferenceUse(identifier, model, cancellationToken));
    }

    private static bool IsReferenceUse(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken)
    {
        while (expression.Parent is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized;
        }

        return expression.Parent switch
        {
            RefExpressionSyntax => true,
            ArgumentSyntax argument => model.GetOperation(argument, cancellationToken) is IArgumentOperation { Parameter.RefKind: not RefKind.None },
            { RawKind: (int)SyntaxKind.MakeRefExpression or (int)SyntaxKind.AddressOfExpression } => true,
            _ => false
        };
    }

    private static StatementSyntax? HighLevelInvocationStatement(ExpressionSyntax expression)
    {
        var value = expression.Parent is AwaitExpressionSyntax awaitExpression ? awaitExpression : expression;
        return value.Parent switch
        {
            ExpressionStatementSyntax statement => statement,
            ReturnStatementSyntax statement => statement,
            EqualsValueClauseSyntax
            {
                Parent: VariableDeclaratorSyntax
                { Parent: VariableDeclarationSyntax { Variables.Count: 1, Parent: LocalDeclarationStatementSyntax statement } }
            } => statement,
            _ => null
        };
    }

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
            SyntaxFactory.ParseExpression(mapper.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + mapper.Name)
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

    private static ArgumentSyntax[]? ForwardedArguments(IMethodSymbol mapper, IObjectCreationOperation actual, IObjectCreationOperation mapped)
    {
        if (mapper.Parameters.Length != actual.Arguments.Length
            || mapped.Arguments.Any(argument => argument.Value is not IParameterReferenceOperation parameter
                || parameter.Parameter.Ordinal != argument.Parameter?.Ordinal || parameter.Parameter.RefKind != RefKind.None
                || !HttpSymbols.Same(parameter.Type, argument.Parameter.Type)))
        {
            return null;
        }

        return [.. actual.Arguments.OrderBy(argument => argument.Syntax.SpanStart).Select(argument => ((ArgumentSyntax)argument.Syntax)
            .WithNameColon(SyntaxFactory.NameColon(mapper.Parameters[argument.Parameter!.Ordinal].Name)))];
    }

    private static ArgumentSyntax[]? MemberArguments(IMethodSymbol mapper, IObjectCreationOperation actual, IObjectCreationOperation mapped)
    {
        if (mapper.Parameters.Length != 1 || mapper.Parameters[0] is not { RefKind: RefKind.None, Type.IsReferenceType: true } parameter
            || actual.Arguments.Length == 0)
        {
            return null;
        }

        var originalArguments = actual.Arguments.OrderBy(argument => argument.Syntax.SpanStart).ToArray();
        var mappedArguments = mapped.Arguments.OrderBy(argument => argument.Syntax.SpanStart).ToArray();
        ISymbol? source = null;
        ExpressionSyntax? receiver = null;
        for (var index = 0; index < originalArguments.Length; index++)
        {
            if (originalArguments[index].Parameter?.Ordinal != mappedArguments[index].Parameter?.Ordinal
                || originalArguments[index].Value is not IPropertyReferenceOperation { Instance: { } instance } original
                || mappedArguments[index].Value is not IPropertyReferenceOperation { Instance: IParameterReferenceOperation root } forwarded
                || !HttpSymbols.Same(root.Parameter, parameter) || !HttpSymbols.Same(original.Property, forwarded.Property)
                || !IsAutoProperty(original.Property)
                || original.Arguments.Length != 0 || forwarded.Arguments.Length != 0
                || !HttpSymbols.Same(instance.Type, parameter.Type) || instance.Syntax is not IdentifierNameSyntax syntax)
            {
                return null;
            }

            var symbol = instance switch
            {
                IParameterReferenceOperation reference when reference.Parameter.RefKind == RefKind.None => (ISymbol)reference.Parameter,
                ILocalReferenceOperation reference when reference.Local.RefKind == RefKind.None => reference.Local,
                _ => null
            };
            if (symbol is null || source is not null && !HttpSymbols.Same(source, symbol))
            {
                return null;
            }

            source = symbol;
            receiver = syntax;
        }

        return receiver is null ? null : [SyntaxFactory.Argument(receiver.WithoutTrivia())
            .WithNameColon(SyntaxFactory.NameColon(parameter.Name))];
    }

    private static bool IsAutoProperty(IPropertySymbol property)
    {
        return !property.IsVirtual && !property.IsOverride && property.DeclaringSyntaxReferences.Any(reference =>
            reference.GetSyntax() switch
            {
                ParameterSyntax => true,
                PropertyDeclarationSyntax { AccessorList: { } accessors } =>
                    accessors.Accessors.Any(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration)
                        && accessor.Body is null && accessor.ExpressionBody is null),
                _ => false
            });
    }

    private sealed class MapperCall(IMethodSymbol method, ArgumentSyntax[] arguments)
    {
        internal IMethodSymbol Method { get; } = method;
        internal ArgumentSyntax[] Arguments { get; } = arguments;
    }
}
