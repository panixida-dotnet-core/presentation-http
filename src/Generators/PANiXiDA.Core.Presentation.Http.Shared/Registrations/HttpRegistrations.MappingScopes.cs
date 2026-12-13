using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private readonly INamedTypeSymbol? routeBuilder = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointRouteBuilder);
    private readonly INamedTypeSymbol? conventionBuilder = httpSymbols.Compilation.GetTypeByMetadataName(HttpMetadataNames.EndpointConventionBuilder);

    private MappingScope MappingCalls(IMethodSymbol method, MappingScope? caller = null, IInvocationOperation? call = null)
    {
        var scope = new MappingScope(method, caller, call);
        foreach (var invocation in HttpOperations.Invocations(method, symbols.Compilation, cancellationToken, includeNestedFunctions: false))
        {
            scope.Calls.Add(new ScopedOperation(scope, invocation));
            var target = invocation.TargetMethod;
            if (CanInspectHelper(target) && !scope.Contains(target))
            {
                scope.Helpers.Add(invocation.Syntax.Span, MappingCalls(target, scope, invocation));
            }
        }

        return scope;
    }

    private bool CanInspectHelper(IMethodSymbol method) =>
        method.DeclaringSyntaxReferences.Any(reference => symbols.Compilation.ContainsSyntaxTree(reference.SyntaxTree))
        && !method.IsVirtual && !method.IsOverride && !method.IsAbstract
        && (method.MethodKind == MethodKind.LocalFunction || method.Parameters.Any(parameter =>
            IsBuilderType(parameter.Type, routeBuilder) || IsBuilderType(parameter.Type, conventionBuilder)));

    private static bool IsBuilderType(ITypeSymbol type, INamedTypeSymbol? contract) =>
        HttpSymbols.Same(type, contract) || type.AllInterfaces.Any(@interface => HttpSymbols.Same(@interface, contract));

    private ScopedOperation ScopedOrigin(ScopedOperation value)
    {
        while (true)
        {
            var operand = Origin(value.Operation, resolveLocals: false)!;
            if (operand is ILocalReferenceOperation local && HttpOperations.LocalValue(local, cancellationToken) is { } initializer)
            {
                value = new ScopedOperation(DeclaringScope(value.Scope, (IMethodSymbol)local.Local.ContainingSymbol), initializer);
            }
            else if (operand is IParameterReferenceOperation parameter && ParameterSource(value.Scope, parameter) is { } argument)
            {
                value = argument;
            }
            else if (operand is IConversionOperation { OperatorMethod: null, Conversion.IsReference: true } conversion)
            {
                value = value.With(conversion.Operand);
            }
            else if (operand is IInvocationOperation invocation && value.Scope.Helpers.TryGetValue(invocation.Syntax.Span, out var helper)
                && ReturnedValue(helper.Method) is { } returned)
            {
                value = new ScopedOperation(helper, returned);
            }
            else
            {
                return new ScopedOperation(value.Scope, operand);
            }
        }
    }

    private ScopedOperation? ParameterSource(MappingScope scope, IParameterReferenceOperation reference)
    {
        if (!HttpOperations.IsUnmodified(reference, cancellationToken))
        {
            return null;
        }

        var frame = DeclaringScope(scope, (IMethodSymbol)reference.Parameter.ContainingSymbol);
        var argument = frame.Invocation?.Arguments.FirstOrDefault(candidate =>
            HttpSymbols.Same(candidate.Parameter!.OriginalDefinition, reference.Parameter.OriginalDefinition));
        if (argument is not null)
        {
            return new ScopedOperation(frame.Caller!, argument.Value);
        }

        return frame == scope ? null : new ScopedOperation(frame, reference);
    }

    private static MappingScope DeclaringScope(MappingScope frame, IMethodSymbol owner)
    {
        while (frame.Caller is { } parent && !HttpSymbols.Same(HttpSymbols.MethodDefinition(frame.Method), HttpSymbols.MethodDefinition(owner)))
        {
            frame = parent;
        }

        return frame;
    }

    private IOperation? ReturnedValue(IMethodSymbol method)
    {
        var declaration = HttpSymbols.MethodImplementation(method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var (expressionBody, body) = declaration is MethodDeclarationSyntax ordinary
            ? (ordinary.ExpressionBody, ordinary.Body) : LocalFunctionBody((LocalFunctionStatementSyntax)declaration);
        var expression = ReturnExpression(expressionBody, body);
        return expression is null ? null : symbols.Compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, cancellationToken);
    }

    private static (ArrowExpressionClauseSyntax?, BlockSyntax?) LocalFunctionBody(LocalFunctionStatementSyntax local) =>
        (local.ExpressionBody, local.Body);

    private static ExpressionSyntax? ReturnExpression(ArrowExpressionClauseSyntax? expression, BlockSyntax? body) =>
        expression?.Expression ?? (body?.Statements.LastOrDefault() is ReturnStatementSyntax returned
            && body.DescendantNodes(node => node is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
                .OfType<ReturnStatementSyntax>().All(statement => statement == returned)
            ? returned.Expression : null);

    private sealed class MappingScope(IMethodSymbol method, MappingScope? caller, IInvocationOperation? invocation)
    {
        internal IMethodSymbol Method { get; } = method;
        internal MappingScope? Caller { get; } = caller;
        internal IInvocationOperation? Invocation { get; } = invocation;
        internal List<ScopedOperation> Calls { get; } = [];
        internal Dictionary<TextSpan, MappingScope> Helpers { get; } = [];

        internal IEnumerable<ScopedOperation> AllCalls() => Calls.Concat(Helpers.Values.SelectMany(helper => helper.AllCalls()));

        internal bool Contains(IMethodSymbol target) => HttpSymbols.Same(HttpSymbols.MethodDefinition(Method), HttpSymbols.MethodDefinition(target))
            || Caller?.Contains(target) == true;
    }

    private readonly struct ScopedOperation(MappingScope scope, IOperation operation)
    {
        internal MappingScope Scope { get; } = scope;
        internal IOperation Operation { get; } = operation;
        internal SyntaxNode Syntax => Operation.Syntax;

        internal ScopedOperation With(IOperation operation) => new(Scope, operation);

        internal bool Identifies(ScopedOperation other) => Scope == other.Scope && HttpOperations.SameSyntax(Operation, other.Operation);
    }
}
