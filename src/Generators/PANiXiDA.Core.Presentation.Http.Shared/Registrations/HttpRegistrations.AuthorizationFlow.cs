using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool RunTogether(ScopedOperation declaration, ScopedOperation mapping) =>
        RunTogether(declaration, scope => ProjectSyntax(mapping, scope));

    private bool RunTogether(ScopedOperation declaration, Func<MappingScope, SyntaxNode?> registration)
    {
        if (registration(declaration.Scope) is { } projected)
        {
            return RunsWith(declaration.Syntax, projected, declaration.Scope) && RunsBeforeMappingSuspends(declaration, projected);
        }

        return declaration.Scope.Caller is { } caller && !declaration.Scope.Alternative
            && RunsOnEntry(declaration) && RunsBeforeMappingSuspends(declaration)
            && RunTogether(new ScopedOperation(caller, declaration.Scope.Invocation!), registration);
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
        var entry = OutermostSelectedStatement(statement, scope, model);
        return entry.Parent is BlockSyntax
        { Parent: BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax } body
            && EntryReachesBlockStatement(body, entry, scope, model);
    }

    private StatementSyntax OutermostSelectedStatement(StatementSyntax statement, MappingScope scope, SemanticModel model)
    {
        while (SelectedStatementContainer(statement, scope, model) is { } container)
        {
            statement = container;
        }

        return statement;
    }

    private StatementSyntax? SelectedStatementContainer(StatementSyntax statement, MappingScope scope, SemanticModel model) => statement.Parent switch
    {
        BlockSyntax block when block.Parent is not (BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)
            && EntryReachesBlockStatement(block, statement, scope, model) => block,
        IfStatementSyntax branch => EntryCondition(branch.Condition, scope, model) is true ? branch : null,
        ElseClauseSyntax otherwise => SelectedElseContainer((IfStatementSyntax)otherwise.Parent!, scope, model),
        SwitchSectionSyntax section => SelectedSwitchContainer(section, statement, scope, model),
        DoStatementSyntax loop => loop,
        WhileStatementSyntax loop when EntryCondition(loop.Condition, scope, model) is true => loop,
        ForStatementSyntax loop when EntryCondition(loop.Condition, scope, model) is true => loop,
        CommonForEachStatementSyntax loop when EntryReachesArrayLoop(loop, scope, model) => loop,
        UsingStatementSyntax resource => resource,
        FixedStatementSyntax resource => resource,
        LockStatementSyntax monitor when EntryReachesLock(monitor, scope, model) => monitor,
        CheckedStatementSyntax checkedBlock => checkedBlock,
        UnsafeStatementSyntax unsafeBlock => unsafeBlock,
        LabeledStatementSyntax label => label,
        TryStatementSyntax protectedStatement => protectedStatement,
        FinallyClauseSyntax clause => (TryStatementSyntax)clause.Parent!,
        _ => null
    };

    private IfStatementSyntax? SelectedElseContainer(IfStatementSyntax branch, MappingScope scope, SemanticModel model) =>
        EntryCondition(branch.Condition, scope, model) is false ? branch : null;

    private SwitchStatementSyntax? SelectedSwitchContainer(SwitchSectionSyntax section, StatementSyntax statement, MappingScope scope, SemanticModel model)
    {
        var selection = (SwitchStatementSyntax)section.Parent!;
        var operation = (ISwitchOperation)model.GetOperation(selection, cancellationToken)!;
        var chosen = HttpOperations.ReachableSwitchLabels(operation, operand => BoundMappingOperand(scope, operand))
            .Where(path => path.Section is not null || path.Guard is null)
            .All(path => path.Section?.Syntax.Span == section.Span);
        return chosen && EntryReachesStatements(section.Statements, statement, selection, scope, model) ? selection : null;
    }

    private bool EntryReachesBlockStatement(BlockSyntax block, StatementSyntax statement, MappingScope scope, SemanticModel model) =>
        EntryReachesStatements(block.Statements, statement, block, scope, model);

    private bool EntryReachesStatements(SyntaxList<StatementSyntax> statements, StatementSyntax statement, SyntaxNode container, MappingScope scope,
        SemanticModel model)
    {
        var index = statements.IndexOf(statement);
        return index == 0 || IsContinuousRegion(model.AnalyzeControlFlow(statements[0], statements[index - 1]), nested: false,
            isReachableExit: exit => IsReachableMappingExit(container, exit, scope, model));
    }

    private bool IsReachableMappingExit(SyntaxNode container, SyntaxNode exit, MappingScope scope, SemanticModel model) =>
        HttpOperations.IsBoundReachable(model.GetOperation(container, cancellationToken)!, exit, operand => BoundMappingOperand(scope, operand));

    private bool EntryReachesArrayLoop(CommonForEachStatementSyntax loop, MappingScope scope, SemanticModel model) =>
        HttpOperations.IsNonEmptyArray(model.GetOperation(loop.Expression, cancellationToken), operand => BoundMappingOperand(scope, operand));

    private bool EntryReachesLock(LockStatementSyntax monitor, MappingScope scope, SemanticModel model) =>
        HttpOperations.IsKnownLockObject(model.GetOperation(monitor.Expression, cancellationToken),
            operand => BoundMappingOperand(scope, operand), symbols.Compilation, cancellationToken);

    private bool? EntryCondition(ExpressionSyntax? expression, MappingScope scope, SemanticModel model) => expression is null ? true
        : HttpOperations.BoundBoolean(model.GetOperation(expression, cancellationToken), operand => BoundMappingOperand(scope, operand));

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
