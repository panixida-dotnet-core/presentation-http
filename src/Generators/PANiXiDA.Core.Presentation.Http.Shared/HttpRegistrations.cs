using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace PANiXiDA.Core.Presentation.Http.Shared;

internal sealed class HttpRegistrations(HttpSymbols symbols, CancellationToken cancellationToken)
{
    internal IEnumerable<Registration> ForEndpoint(INamedTypeSymbol endpoint)
    {
        var map = HttpSymbols.ContractMap(endpoint, symbols.Endpoint);
        if (map is null)
        {
            yield break;
        }

        var calls = HttpOperations.Invocations(map, symbols.Compilation, cancellationToken).ToArray();
        foreach (var call in calls.Where(IsRegistration))
        {
            var handler = HttpOperations.ResolveLocalValue(HttpOperations.Argument(call, "handler")?.Value
                ?? HttpOperations.Argument(call, "requestDelegate")?.Value, cancellationToken);
            var conventions = calls.Where(convention => !HttpOperations.SameSyntax(convention, call) && AppliesTo(convention, call));
            var receiver = HttpOperations.Receiver(call);
            var routeGroups = MappedGroups(receiver).ToArray();
            var builder = BuilderOrigin(receiver);
            var groupAuthorization = calls.Where(convention => IsAuthorization(convention)
                && RunsWith(convention.Syntax, call.Syntax) && AppliesToGroup(convention, routeGroups, builder));
            yield return new Registration(call, handler, [.. conventions], [.. groupAuthorization]);
        }
    }

    internal IEnumerable<IInvocationOperation[]> GroupAuthorization(INamedTypeSymbol group)
    {
        var map = HttpSymbols.ContractMap(group, symbols.Group);
        if (map is null)
        {
            yield break;
        }

        var calls = HttpOperations.Invocations(map, symbols.Compilation, cancellationToken).ToArray();
        var authorization = calls.Where(IsAuthorization).ToArray();
        foreach (var call in calls.Where(invocation =>
            HttpOperations.IsDeclaredBy(invocation, symbols.EndpointMapper) && invocation.TargetMethod.Name == "MapGroupEndpoints"
            && HttpSymbols.Same(invocation.TargetMethod.TypeArguments[0], group)))
        {
            var routeGroups = RouteGroups(call).ToArray();
            yield return [.. authorization.Where(convention => RunsWith(convention.Syntax, call.Syntax)
                && routeGroups.Any(groupRegistration => AppliesTo(convention, groupRegistration)))];
        }
    }

    private IEnumerable<IInvocationOperation> RouteGroups(IInvocationOperation registration)
    {
        var group = HttpOperations.Argument(registration, "group")?.Value;
        if (group is null)
        {
            yield return registration;
            group = HttpOperations.Argument(registration, "endpoints")?.Value;
        }

        foreach (var mappedGroup in MappedGroups(group))
        {
            yield return mappedGroup;
        }
    }

    private IEnumerable<IInvocationOperation> MappedGroups(IOperation? receiver)
    {
        while (Origin(receiver) is IInvocationOperation mappedGroup && IsMapGroup(mappedGroup))
        {
            yield return mappedGroup;
            receiver = HttpOperations.Receiver(mappedGroup);
        }
    }

    private bool AppliesToGroup(IInvocationOperation convention, IInvocationOperation[] groups, IOperation? builder)
    {
        var origin = Origin(HttpOperations.Receiver(convention));
        return origin is IPropertyReferenceOperation property && IsBuilderGroup(property)
            ? SameBuilder(Origin(property.Instance), builder)
            : groups.Any(group => HttpOperations.SameSyntax(origin, group) && RunsWith(convention.Syntax, group.Syntax));
    }

    private bool RunsWith(SyntaxNode convention, SyntaxNode registration)
    {
        var declaration = convention.FirstAncestorOrSelf<StatementSyntax>();
        var mapping = registration.FirstAncestorOrSelf<StatementSyntax>();
        if (convention.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>() != registration.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>()
            || convention.FirstAncestorOrSelf<LocalFunctionStatementSyntax>() != registration.FirstAncestorOrSelf<LocalFunctionStatementSyntax>()
            || ConditionalBranches(convention, declaration).Except(ConditionalBranches(registration, mapping)).Any())
        {
            return false;
        }

        return declaration == mapping || StatementsRunWith(declaration, mapping);
    }

    private bool StatementsRunWith(StatementSyntax? declaration, StatementSyntax? mapping)
    {
        if (declaration?.Parent is not BlockSyntax block
            || mapping?.AncestorsAndSelf().OfType<StatementSyntax>().FirstOrDefault(statement => statement.Parent == block) is not { } containingMapping)
        {
            return false;
        }

        var declarationIndex = block.Statements.IndexOf(declaration);
        var mappingIndex = block.Statements.IndexOf(containingMapping);
        var nested = containingMapping != mapping;
        if (nested && declarationIndex >= mappingIndex)
        {
            return false;
        }

        var first = Math.Min(declarationIndex, mappingIndex);
        var last = Math.Max(declarationIndex, mappingIndex);
        var model = symbols.Compilation.GetSemanticModel(block.SyntaxTree);
        var flow = model.AnalyzeControlFlow(block.Statements[first], block.Statements[last]);
        return flow is { Succeeded: true, EntryPoints.IsEmpty: true }
            && (nested || flow is { EndPointIsReachable: true, ExitPoints.IsEmpty: true });
    }

    private static IEnumerable<SyntaxNode> ConditionalBranches(SyntaxNode expression, StatementSyntax? statement)
    {
        for (var node = expression; node != statement && node.Parent is { } parent; node = parent)
        {
            if (parent switch
            {
                ConditionalExpressionSyntax condition => condition.Condition != node,
                ConditionalAccessExpressionSyntax access => access.WhenNotNull == node,
                SwitchExpressionArmSyntax => true,
                BinaryExpressionSyntax binary when binary.Kind() is
                    SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression => binary.Right == node,
                _ => false
            })
            {
                yield return node;
            }
        }
    }

    private static bool SameBuilder(IOperation? left, IOperation? right)
    {
        return (left, right) switch
        {
            (IParameterReferenceOperation first, IParameterReferenceOperation second) => HttpSymbols.Same(first.Parameter, second.Parameter),
            (ILocalReferenceOperation first, ILocalReferenceOperation second) => HttpSymbols.Same(first.Local, second.Local),
            (_, { } operation) => HttpOperations.SameSyntax(left, operation),
            _ => false
        };
    }

    internal bool IsAuthorization(IInvocationOperation call)
    {
        return call.TargetMethod.Name is "AllowAnonymous" or "RequireAuthorization"
            && HttpOperations.IsDeclaredBy(call, symbols.AuthorizationExtensions);
    }

    internal bool IsMetadata(IInvocationOperation call, string name)
    {
        return call.TargetMethod.Name == name
            && (HttpOperations.IsDeclaredBy(call, symbols.OpenApiExtensions)
                || HttpOperations.IsDeclaredBy(call, symbols.ConventionExtensions)
                || HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions));
    }

    private bool IsRegistration(IInvocationOperation call)
    {
        return call.TargetMethod.Name is "Map" or "MapGet" or "MapPost" or "MapPut" or "MapDelete" or "MapPatch" or "MapMethods" or "MapFallback"
            && (HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions)
                || call.TargetMethod.Name == "MapFallback" && HttpOperations.IsDeclaredBy(call, symbols.FallbackExtensions))
            && (HttpSymbols.Same(HttpOperations.Unwrap(HttpOperations.Receiver(call))?.Type, symbols.MapBuilder)
                || HttpSymbols.Same(BuilderOrigin(HttpOperations.Receiver(call))?.Type, symbols.MapBuilder));
    }

    private bool IsBuilderGroup(IPropertyReferenceOperation property)
    {
        return property.Property.Name == "Group" && HttpSymbols.Same(property.Property.ContainingType, symbols.MapBuilder);
    }

    private IOperation? BuilderOrigin(IOperation? receiver)
    {
        if (MappedGroups(receiver).LastOrDefault() is { } group)
        {
            receiver = HttpOperations.Receiver(group);
        }

        var origin = Origin(receiver);
        return origin is IPropertyReferenceOperation property && IsBuilderGroup(property)
            ? Origin(property.Instance)
            : origin;
    }

    private bool IsMapGroup(IInvocationOperation call)
    {
        return call.TargetMethod.Name == "MapGroup" && HttpOperations.IsDeclaredBy(call, symbols.RouteExtensions);
    }

    private bool AppliesTo(IInvocationOperation convention, IInvocationOperation registration)
    {
        return RunsWith(convention.Syntax, registration.Syntax)
            && HttpOperations.SameSyntax(Origin(HttpOperations.Receiver(convention)), registration);
    }

    private IOperation? Origin(IOperation? value)
    {
        while (true)
        {
            value = HttpOperations.Unwrap(value);
            switch (value)
            {
                case ILocalReferenceOperation local:
                    var initializer = HttpOperations.LocalValue(local, cancellationToken);
                    if (initializer is null)
                    {
                        return value;
                    }

                    value = initializer;
                    break;
                case IInvocationOperation invocation when
                    HttpOperations.IsDeclaredBy(invocation, symbols.MapBuilder) && invocation.TargetMethod.Name == "ApplyMetadata":
                    value = HttpOperations.Argument(invocation, "builder")?.Value;
                    break;
                case IInvocationOperation invocation when IsFluentConvention(invocation):
                    value = HttpOperations.Receiver(invocation);
                    break;
                default:
                    return value;
            }
        }
    }

    private bool IsFluentConvention(IInvocationOperation invocation)
    {
        return IsAuthorization(invocation) || HttpOperations.IsDeclaredBy(invocation, symbols.ConventionExtensions)
            || HttpOperations.IsDeclaredBy(invocation, symbols.OpenApiExtensions)
            || HttpOperations.IsDeclaredBy(invocation, symbols.VersioningExtensions)
            || symbols.MiddlewareConventionExtensions.Any(type => HttpOperations.IsDeclaredBy(invocation, type))
            || HttpOperations.IsDeclaredBy(invocation, symbols.EndpointFilters) && invocation.TargetMethod.Name is "AddEndpointFilter" or "AddEndpointFilterFactory"
            || HttpOperations.IsDeclaredBy(invocation, symbols.RouteExtensions) && invocation.TargetMethod.Name is "Accepts" or "Produces";
    }

    internal sealed class Registration(IInvocationOperation call, IOperation? handler, IInvocationOperation[] conventions, IInvocationOperation[] groupAuthorization)
    {
        internal IInvocationOperation Call { get; } = call;
        internal IOperation? Handler { get; } = handler;
        internal IInvocationOperation[] Conventions { get; } = conventions;
        internal IInvocationOperation[] GroupAuthorization { get; } = groupAuthorization;

        internal IMethodSymbol? HandlerMethod => Handler switch
        {
            IMethodReferenceOperation method => method.Method,
            IAnonymousFunctionOperation lambda => lambda.Symbol,
            _ => null
        };
    }
}
