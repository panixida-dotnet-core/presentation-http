using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool RunTogether(ScopedOperation declaration, ScopedOperation mapping)
    {
        if (ProjectSyntax(mapping, declaration.Scope) is { } projected)
        {
            return RunsWith(declaration.Syntax, projected) && RunsBeforeMappingSuspends(declaration, projected);
        }

        return !declaration.Scope.Alternative && RunsOnEntry(declaration) && RunsBeforeMappingSuspends(declaration)
            && RunTogether(new ScopedOperation(declaration.Scope.Caller!, declaration.Scope.Invocation!), mapping);
    }

    private bool RunsOnEntry(ScopedOperation operation)
    {
        var syntax = operation.Syntax;
        var ancestors = syntax.Ancestors().TakeWhile(node => node is not
            (BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax));
        var statement = syntax.FirstAncestorOrSelf<StatementSyntax>();
        var expressionLambda = operation.Scope.Lambda?.Syntax is LambdaExpressionSyntax { ExpressionBody: not null } lambda ? lambda : null;
        if (ConditionalBranches(syntax, (SyntaxNode?)expressionLambda ?? statement).Any())
        {
            return false;
        }

        if (expressionLambda is not null || ancestors.OfType<ArrowExpressionClauseSyntax>().Any())
        {
            return true;
        }

        if (statement is not (ExpressionStatementSyntax or LocalDeclarationStatementSyntax or ReturnStatementSyntax)
            || statement.Parent is not BlockSyntax
            { Parent: BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax } body)
        {
            return false;
        }

        var index = body.Statements.IndexOf(statement);
        return index == 0 || IsContinuousRegion(symbols.Compilation.GetSemanticModel(body.SyntaxTree)
            .AnalyzeControlFlow(body.Statements[0], body.Statements[index - 1]), nested: false);
    }

    private static SyntaxNode? ProjectSyntax(ScopedOperation operation, MappingScope ancestor)
    {
        var syntax = operation.Syntax;
        for (var scope = operation.Scope; scope != ancestor; scope = scope.Caller)
        {
            if (scope.Caller is null)
            {
                return null;
            }

            syntax = scope.Invocation!.Syntax;
        }

        return syntax;
    }
}
