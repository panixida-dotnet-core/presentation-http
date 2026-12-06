using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes;

internal static partial class HttpEdits
{
    private static Solution? InlineMapper(Document document, SemanticModel model, SyntaxNode node, CancellationToken cancellationToken)
    {
        var argument = node.FirstAncestorOrSelf<ArgumentSyntax>();
        if (argument is null || argument.Parent?.Parent is not InvocationExpressionSyntax syntax
            || model.GetOperation(syntax, cancellationToken) is not IInvocationOperation send
            || send.TargetMethod.Name is not (HttpMemberNames.SendAsync or HttpMemberNames.QueryAsync)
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
}
