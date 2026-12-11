using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Architecture;
using PANiXiDA.Core.Presentation.Http.Shared.Registrations;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Behavior;

internal static class HttpMediatorAnalyzer
{
    private static readonly ImmutableDictionary<string, string?> s_generated =
        ImmutableDictionary<string, string?>.Empty.Add(HttpDiagnosticProperties.GeneratedDeclaration, null);

    internal static void Register(CompilationStartAnalysisContext start, INamedTypeSymbol? endpointContract)
    {
        var messages = new HttpMediatorMessages(start.Compilation);
        var symbols = new HttpSymbols(start.Compilation);
        start.RegisterSymbolAction(context => AnalyzeExternalHandlers(context, symbols, messages), SymbolKind.NamedType);
        start.RegisterSyntaxNodeAction(context =>
        {
            var syntax = (InvocationExpressionSyntax)context.Node;
            if (MethodName(syntax) is not (HttpMemberNames.SendAsync or HttpMemberNames.QueryAsync)
                || context.SemanticModel.GetOperation(syntax, context.CancellationToken) is not IInvocationOperation operation
                || HttpMediatorMessages.OwningEndpoint(context.ContainingSymbol!.ContainingType, endpointContract) is not { } endpoint)
            {
                return;
            }

            var diagnostic = Check(messages, operation, endpoint, context.Compilation, context.CancellationToken, context.IsGeneratedCode);
            if (diagnostic is not null)
            {
                context.ReportDiagnostic(diagnostic);
            }
        }, SyntaxKind.InvocationExpression);
    }

    private static void AnalyzeExternalHandlers(SymbolAnalysisContext context, HttpSymbols symbols, HttpMediatorMessages messages)
    {
        var endpoint = (INamedTypeSymbol)context.Symbol;
        if (!HttpSymbols.IsConcrete(endpoint) || !HttpSymbols.Implements(endpoint, symbols.Endpoint))
        {
            return;
        }

        var registrations = new HttpRegistrations(symbols, context.CancellationToken);
        var handlers = registrations.ForEndpoint(endpoint).Select(registration => registration.HandlerMethod)
            .OfType<IMethodSymbol>().Where(handler => !HttpSymbols.Same(HttpMediatorMessages.OwningEndpoint(handler.ContainingType, symbols.Endpoint), endpoint))
            .Distinct<IMethodSymbol>(SymbolEqualityComparer.Default);
        foreach (var operation in handlers.SelectMany(handler => HttpOperations.Invocations(handler, context.Compilation, context.CancellationToken)))
        {
            var diagnostic = Check(messages, operation, endpoint, context.Compilation, context.CancellationToken, context.IsGeneratedCode);
            if (diagnostic is not null)
            {
                context.ReportDiagnostic(diagnostic);
            }
        }
    }

    private static Diagnostic? Check(HttpMediatorMessages messages, IInvocationOperation operation, INamedTypeSymbol endpoint, Compilation compilation,
        CancellationToken token, bool generated)
    {
        if (messages.MessageArgument(operation) is not { } argument
            || HttpOperations.Unwrap(argument.Value) is IInvocationOperation mapper
                && HttpMediatorMessages.IsSliceMapper(mapper.TargetMethod, endpoint, compilation, token))
        {
            return null;
        }

        return Diagnostic.Create(HttpRules.MediatorMapping, argument.Value.Syntax.GetLocation(),
            generated ? s_generated : [], operation.TargetMethod.Name);
    }

    private static string? MethodName(InvocationExpressionSyntax syntax) => syntax.Expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        SimpleNameSyntax name => name.Identifier.ValueText,
        _ => null
    };
}
