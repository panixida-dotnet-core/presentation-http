using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool RunTogether(ScopedOperation declaration, ScopedOperation mapping)
    {
        var syntax = declaration.Syntax;
        for (var scope = declaration.Scope; ; scope = scope.Caller!)
        {
            if (ProjectSyntax(mapping, scope) is { } projected)
            {
                return RunsWith(syntax, projected);
            }

            if (!RunsOnEntry(syntax))
            {
                return false;
            }

            syntax = scope.Invocation!.Syntax;
        }
    }

    private bool RunsOnEntry(SyntaxNode syntax)
    {
        var ancestors = syntax.Ancestors().TakeWhile(node => node is not (BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax));
        var statement = syntax.FirstAncestorOrSelf<StatementSyntax>();
        if (ConditionalBranches(syntax, statement).Any())
        {
            return false;
        }

        if (ancestors.OfType<ArrowExpressionClauseSyntax>().Any())
        {
            return true;
        }

        if (statement is not (ExpressionStatementSyntax or LocalDeclarationStatementSyntax or ReturnStatementSyntax)
            || statement.Parent is not BlockSyntax { Parent: BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax } body)
        {
            return false;
        }

        var index = body.Statements.IndexOf(statement);
        return index == 0 || IsContinuousRegion(symbols.Compilation.GetSemanticModel(body.SyntaxTree)
            .AnalyzeControlFlow(body.Statements[0], body.Statements[index - 1])!, nested: false);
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
