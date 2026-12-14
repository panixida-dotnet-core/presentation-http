using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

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

        return statement is ExpressionStatementSyntax or LocalDeclarationStatementSyntax or ReturnStatementSyntax
            && EntryReachesStatement(statement, operation.Scope, symbols.Compilation.GetSemanticModel(syntax.SyntaxTree));
    }

    private bool EntryReachesStatement(StatementSyntax statement, MappingScope scope, SemanticModel model)
    {
        if (statement.Parent is BlockSyntax block)
        {
            return EntryReachesBlockStatement(block, statement, scope, model)
                && (block.Parent is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax
                    || EntryReachesStatement(block, scope, model));
        }

        return statement.Parent switch
        {
            IfStatementSyntax branch => EntryCondition(branch, scope, model) is true && EntryReachesStatement(branch, scope, model),
            ElseClauseSyntax otherwise => EntryReachesElse((IfStatementSyntax)otherwise.Parent!, scope, model),
            _ => false
        };
    }

    private bool EntryReachesElse(IfStatementSyntax branch, MappingScope scope, SemanticModel model) =>
        EntryCondition(branch, scope, model) is false && EntryReachesStatement(branch, scope, model);

    private bool EntryReachesBlockStatement(BlockSyntax block, StatementSyntax statement, MappingScope scope, SemanticModel model)
    {
        var index = block.Statements.IndexOf(statement);
        return index == 0 || IsContinuousRegion(model.AnalyzeControlFlow(block.Statements[0], block.Statements[index - 1]), nested: false,
            isReachableExit: exit => HttpOperations.IsBoundReachable(model.GetOperation(block, cancellationToken)!, exit,
                operand => BoundMappingOperand(scope, operand)));
    }

    private bool? EntryCondition(IfStatementSyntax branch, MappingScope scope, SemanticModel model) =>
        HttpOperations.BoundBoolean(model.GetOperation(branch.Condition, cancellationToken), operand => BoundMappingOperand(scope, operand));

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
