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

    private MappingScope MappingCalls(IMethodSymbol method, MappingScope? caller = null, IOperation? call = null,
        IAnonymousFunctionOperation? lambda = null, bool alternative = false, MappingScope? lexicalParent = null,
        ExternalCallbackInvocation? externalCallback = null)
    {
        var scope = new MappingScope(method, caller, call, lambda, alternative, lexicalParent, externalCallback);
        if (scope.NeverInvoked)
        {
            return scope;
        }

        var invocations = MappingBodies(scope).SelectMany(body => HttpOperations.BoundInvocations(body, operand => BoundMappingOperand(scope, operand)));
        foreach (var invocation in invocations.OrderBy(operation => operation.Syntax.Span.End).ThenBy(operation => operation.Syntax.Span.Length))
        {
            scope.Calls.Add(new ScopedOperation(scope, invocation));
            var helpers = CalledMappingHelpers(invocation, scope).ToArray();
            if (helpers.Length > 0)
            {
                scope.Helpers.Add(invocation.Syntax.Span, helpers);
            }
        }

        return scope;
    }

    private IEnumerable<MappingScope> CalledMappingHelpers(IInvocationOperation invocation, MappingScope scope)
    {
        var target = invocation.TargetMethod;
        return target.MethodKind == MethodKind.DelegateInvoke
            ? DelegateScopes(new ScopedOperation(scope, HttpOperations.DelegateReceiver(invocation)), scope, invocation)
            : InspectMappingHelper(target, scope, invocation);
    }

    private IEnumerable<MappingScope> DelegateScopes(ScopedOperation receiver, MappingScope scope, IInvocationOperation invocation,
        bool alternative = false)
    {
        var origin = ScopedOrigin(receiver);
        var combined = HttpOperations.CombinedDelegateOperands(origin.Operation, origin.Scope, MappingOperand,
            cancellationToken);
        if (combined is not null)
        {
            return CombinedDelegateScopes(combined, scope, invocation, alternative);
        }

        return origin.Operation switch
        {
            IAnonymousFunctionOperation lambda when !IsActiveMappingCall(lambda.Symbol, scope, invocation, origin.Scope) =>
                [MappingCalls(lambda.Symbol, scope, invocation, lambda, alternative, lexicalParent: origin.Scope)],
            IMethodReferenceOperation method => InspectMappingHelper(method.Method, scope, invocation, alternative, lexicalParent: origin.Scope),
            ISimpleAssignmentOperation assignment => DelegateScopes(origin.With(assignment.Value), scope, invocation, alternative),
            IConditionalOperation conditional => SelectedDelegateScopes(ConditionalValues(origin, conditional), scope, invocation, alternative),
            ISwitchExpressionOperation selection => SelectedDelegateScopes(SwitchValues(origin, selection), scope, invocation, alternative),
            ICoalesceOperation coalesce => SelectedDelegateScopes(CoalescedValues(origin, coalesce), scope, invocation, alternative),
            IInvocationOperation => FactoryDelegateScopes(origin, scope, invocation, alternative),
            _ => []
        };
    }

    private IEnumerable<MappingScope> CombinedDelegateScopes((IOperation Operation, MappingScope Scope)[] operands, MappingScope scope,
        IInvocationOperation invocation, bool alternative)
    {
        var last = HttpOperations.LastDelegateOperand(operands, MappingOperand, cancellationToken);
        var preceding = new List<MappingScope>();
        for (var index = 0; index < operands.Length; index++)
        {
            var (operation, declaration) = operands[index];
            var targets = DelegateScopes(new ScopedOperation(declaration, operation), scope, invocation, alternative).ToArray();
            foreach (var target in targets)
            {
                target.DiscardsResult |= index != last;
                target.PrecedingDelegateTargets = [.. preceding, .. target.PrecedingDelegateTargets];
                yield return target;
            }

            preceding.AddRange(targets);
        }
    }

    private (IOperation Operation, MappingScope Scope) MappingOperand(IOperation operand, MappingScope scope)
    {
        var value = ScopedOrigin(new ScopedOperation(scope, operand));
        return (value.Operation, value.Scope);
    }

    private IEnumerable<MappingScope> FactoryDelegateScopes(ScopedOperation origin, MappingScope scope, IInvocationOperation invocation, bool alternative)
    {
        var values = FactoryValues(origin).ToArray();
        return values.SelectMany(value => DelegateScopes(value, scope, invocation, alternative || values.Length > 1 || value.Scope.Alternative));
    }

    private IEnumerable<MappingScope> SelectedDelegateScopes(ScopedOperation[] operands, MappingScope scope,
        IInvocationOperation invocation, bool alternative) =>
        operands.SelectMany(operand => DelegateScopes(operand, scope, invocation, alternative || operands.Length > 1));

    private ScopedOperation[] CoalescedValues(ScopedOperation origin, ICoalesceOperation coalesce)
    {
        var left = ScopedOrigin(origin.With(coalesce.Value)).Operation;
        return [.. HttpOperations.CoalesceOperands(coalesce, left).Select(origin.With)];
    }

    private ScopedOperation[] ConditionalValues(ScopedOperation origin, IConditionalOperation conditional)
    {
        if (HttpOperations.BoundBoolean(conditional.Condition, operand => BoundMappingOperand(origin.Scope, operand)) is { } selected)
        {
            return [origin.With(selected ? conditional.WhenTrue : conditional.WhenFalse!)];
        }

        return [origin.With(conditional.WhenTrue), origin.With(conditional.WhenFalse!)];
    }

    private ScopedOperation[] SwitchValues(ScopedOperation origin, ISwitchExpressionOperation selection) =>
        [.. HttpOperations.ReachableSwitchArms(selection, operand => ScopedOrigin(origin.With(operand)).Operation).Select(arm => origin.With(arm.Value))];

    private IEnumerable<MappingScope> InspectMappingHelper(IMethodSymbol method, MappingScope scope, IInvocationOperation invocation,
        bool alternative = false, MappingScope? lexicalParent = null) =>
        CanInspectHelper(method, invocation.TargetMethod.MethodKind == MethodKind.DelegateInvoke
            || HttpOperations.IsFrameworkTaskScheduling(invocation, symbols.Compilation))
            && !IsActiveMappingCall(method, scope, invocation, lexicalParent ?? scope)
            ? [MappingCalls(method, scope, invocation, alternative: alternative, lexicalParent: lexicalParent)] : [];

    private bool IsActiveMappingCall(IMethodSymbol method, MappingScope scope, IOperation call, MappingScope lexicalScope)
    {
        var definition = HttpSymbols.MethodDefinition(method);
        for (var ancestor = scope; ancestor is not null; ancestor = ancestor.Caller)
        {
            if (HttpOperations.SuppressesTypeInitializer(method, ancestor.Method)
                || HttpSymbols.Same(HttpSymbols.MethodDefinition(ancestor.Method), definition)
                && SameMappingCall(ancestor, scope, call)
                && (method.MethodKind is not (MethodKind.AnonymousFunction or MethodKind.LocalFunction)
                    || SameMappingClosure(ancestor.LexicalParent!, lexicalScope)))
            {
                return true;
            }
        }

        return false;
    }

    private bool SameMappingCall(MappingScope previous, MappingScope caller, IOperation call)
    {
        return previous.Call is { } active && HttpOperations.SameSyntax(active, call)
            && HttpOperations.SameCallArgumentOrigins(active, call,
                operand => ScopedOrigin(new ScopedOperation(previous.Caller!, operand), expandFactories: false).Operation,
                operand => ScopedOrigin(new ScopedOperation(caller, operand), expandFactories: false).Operation);
    }

    private bool SameMappingClosure(MappingScope previous, MappingScope current)
    {
        return Equals(previous.CreationSite, current.CreationSite)
            && HttpOperations.SameCallArgumentOrigins(previous.Call, current.Call,
                operand => ScopedOrigin(new ScopedOperation(previous.Caller!, operand), expandFactories: false).Operation,
                operand => ScopedOrigin(new ScopedOperation(current.Caller!, operand), expandFactories: false).Operation);
    }

    private bool CanInspectHelper(IMethodSymbol method, bool invokedAsDelegate) => invokedAsDelegate
        ? !HttpSymbols.MethodImplementation(method).IsIterator && HttpOperations.CanInspectImplementation(method, symbols.Compilation)
        : method.DeclaringSyntaxReferences.Any(reference => symbols.Compilation.ContainsSyntaxTree(reference.SyntaxTree))
        && !method.IsVirtual && !method.IsOverride && !method.IsAbstract && !HttpSymbols.MethodImplementation(method).IsIterator
        && (method.MethodKind == MethodKind.LocalFunction || method.ReturnType.TypeKind == TypeKind.Delegate || method.Parameters.Any(parameter =>
            parameter.Type.TypeKind == TypeKind.Delegate || IsBuilderType(parameter.Type, routeBuilder) || IsBuilderType(parameter.Type, conventionBuilder)));

    private static bool IsBuilderType(ITypeSymbol type, INamedTypeSymbol? contract) =>
        HttpSymbols.Same(type, contract) || type.AllInterfaces.Any(@interface => HttpSymbols.Same(@interface, contract));

    private ScopedOperation ScopedOrigin(ScopedOperation value, bool expandFactories = true)
    {
        while (true)
        {
            var operand = Origin(value.Operation, resolveLocals: false, retainValueConversions: true)!;
            if (operand is ILocalReferenceOperation local && HttpOperations.LocalValue(local, cancellationToken, includeSwitchSections: true) is { } initializer)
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
            else if (expandFactories && operand is IInvocationOperation invocation && value.Scope.Helpers.TryGetValue(invocation.Syntax.Span, out var helpers)
                && HttpSymbols.SingleOrDefaultIfUnique(ResultScopes(helpers)) is { Alternative: false } helper
                && ReturnedValue(helper) is { } returned
                && HttpOperations.Unwrap(returned) is not IThrowOperation)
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
        var argument = HttpOperations.CallParameterValues(frame.Call, reference.Parameter, cancellationToken).FirstOrDefault();
        if (argument is not null)
        {
            return new ScopedOperation(frame.Caller!, argument);
        }

        if (frame.ExternalCallback is { Input: { } input })
        {
            return input;
        }

        return frame == scope ? null : new ScopedOperation(frame, reference);
    }

    private static MappingScope DeclaringScope(MappingScope frame, IMethodSymbol owner)
    {
        while (frame.LexicalParent is { } parent && !HttpSymbols.Same(HttpSymbols.MethodDefinition(frame.Method), HttpSymbols.MethodDefinition(owner)))
        {
            frame = parent;
        }

        return frame;
    }

    private IOperation? ReturnedValue(MappingScope scope)
    {
        if (scope.Lambda is { } lambda)
        {
            return HttpSymbols.SingleOrDefaultIfUnique(HttpOperations.ReturnValues(lambda.Body, symbols.Compilation).OfType<IOperation>());
        }

        var declaration = HttpSymbols.MethodImplementation(scope.Method).DeclaringSyntaxReferences[0].GetSyntax(cancellationToken);
        var (expressionBody, body) = declaration is MethodDeclarationSyntax ordinary
            ? (ordinary.ExpressionBody, ordinary.Body) : LocalFunctionBody((LocalFunctionStatementSyntax)declaration);
        var expression = ReturnExpression(expressionBody, body);
        return expression is null ? null : symbols.Compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, cancellationToken);
    }

    private IEnumerable<ScopedOperation> FactoryValues(ScopedOperation operation)
    {
        return operation.Scope.Helpers.TryGetValue(operation.Syntax.Span, out var factories)
            ? ResultScopes(factories).SelectMany(ReachableReturnedValues) : [];
    }

    private static IEnumerable<MappingScope> ResultScopes(IEnumerable<MappingScope> scopes) =>
        scopes.Where(scope => !scope.DiscardsResult);

    private IEnumerable<ScopedOperation> ReachableReturnedValues(MappingScope method)
    {
        return MappingBodies(method).SelectMany(body => HttpOperations.BoundReturnValues(body, symbols.Compilation,
                operand => BoundMappingOperand(method, operand))).OfType<IOperation>()
            .Select(value => new ScopedOperation(method, value));
    }

    private IEnumerable<IOperation> MappingBodies(MappingScope scope) =>
        scope.Lambda is { } lambda ? [lambda.Body] : HttpOperations.MethodBodies(scope.Method, symbols.Compilation, cancellationToken);

    private IOperation BoundMappingOperand(MappingScope scope, IOperation operand) =>
        ScopedOrigin(new ScopedOperation(scope, operand), expandFactories: false).Operation;

    private static (ArrowExpressionClauseSyntax?, BlockSyntax?) LocalFunctionBody(LocalFunctionStatementSyntax local) =>
        (local.ExpressionBody, local.Body);

    private static ExpressionSyntax? ReturnExpression(ArrowExpressionClauseSyntax? expression, BlockSyntax? body) =>
        expression?.Expression ?? (body?.Statements.LastOrDefault() is ReturnStatementSyntax returned
            && body.DescendantNodes(node => node is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax))
                .OfType<ReturnStatementSyntax>().All(statement => statement == returned)
            ? returned.Expression : null);

    private sealed class MappingScope(IMethodSymbol method, MappingScope? caller, IOperation? call, IAnonymousFunctionOperation? lambda,
        bool alternative, MappingScope? lexicalParent, ExternalCallbackInvocation? externalCallback = null)
    {
        internal IMethodSymbol Method { get; } = method;
        internal MappingScope? Caller { get; } = caller;
        internal MappingScope? LexicalParent { get; } = lexicalParent ?? caller;
        internal IOperation? Call { get; } = call;
        internal IInvocationOperation? Invocation { get; } = call as IInvocationOperation;
        internal Location? CreationSite { get; } = call?.Syntax.GetLocation();
        internal IAnonymousFunctionOperation? Lambda { get; } = lambda;
        internal ExternalCallbackInvocation? ExternalCallback { get; } = externalCallback;
        internal bool NeverInvoked { get; } = externalCallback?.NeverInvoked == true || (lexicalParent ?? caller)?.NeverInvoked == true;
        internal bool Alternative { get; } = alternative;
        internal bool DiscardsResult { get; set; }
        internal MappingScope[] PrecedingDelegateTargets { get; set; } = [];
        internal Func<AuthorizationPath, bool>[] PrecedingExternalCallbacks { get; set; } = [];
        internal List<ScopedOperation> Calls { get; } = [];
        internal Dictionary<TextSpan, MappingScope[]> Helpers { get; } = [];

        internal IEnumerable<MappingScope> SelfAndHelpers() =>
            Helpers.Values.SelectMany(helpers => helpers).SelectMany(helper => helper.SelfAndHelpers()).Prepend(this);

        internal IEnumerable<ScopedOperation> AllCalls() => SelfAndHelpers().SelectMany(scope => scope.Calls);

        internal IMethodSymbol[] MethodPath() => LexicalParent is null ? [Method] : [.. LexicalParent.MethodPath(), Method];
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
