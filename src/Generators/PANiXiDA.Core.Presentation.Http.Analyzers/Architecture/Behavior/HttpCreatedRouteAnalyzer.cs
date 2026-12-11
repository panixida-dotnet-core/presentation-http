using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Behavior;

internal static class HttpCreatedRouteAnalyzer
{
    private static readonly ImmutableDictionary<string, string?> s_generated =
        ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.GeneratedDeclaration, null);

    internal static void Register(CompilationStartAnalysisContext start, INamedTypeSymbol? endpointContract)
    {
        var scope = new HttpCreatedRouteScope(start.Compilation, endpointContract, start.CancellationToken);
        start.RegisterSyntaxNodeAction(context => Analyze(context, scope, endpointContract), SyntaxKind.InvocationExpression);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, HttpCreatedRouteScope scope, INamedTypeSymbol? endpointContract)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (!IsCreatedAtRouteSyntax(invocation)
            || context.SemanticModel.GetOperation(invocation, context.CancellationToken) is not IInvocationOperation operation
            || HttpCreatedRoutes.RouteNameArgument(operation) is not { } route
            || HttpCreatedRoutes.IsNamed(route) && HttpCreatedRoutes.IsEndpointName(route.Value, endpointContract)
            || !scope.Contains(invocation, context.SemanticModel, context.CancellationToken))
        {
            return;
        }

        var location = route.IsImplicit ? invocation.GetLocation() : route.Value.Syntax.GetLocation();
        context.ReportDiagnostic(Diagnostic.Create(HttpRules.CreatedRoute, location, context.IsGeneratedCode ? s_generated : []));
    }

    private static bool IsCreatedAtRouteSyntax(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: HttpMemberNames.CreatedAtRoute }
            or SimpleNameSyntax { Identifier.ValueText: HttpMemberNames.CreatedAtRoute };
}
