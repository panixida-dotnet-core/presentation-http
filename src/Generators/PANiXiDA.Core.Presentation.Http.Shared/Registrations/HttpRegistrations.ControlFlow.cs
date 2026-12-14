using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private bool RunsWith(SyntaxNode convention, SyntaxNode registration, MappingScope? scope = null)
    {
        var declaration = convention.FirstAncestorOrSelf<StatementSyntax>();
        var mapping = registration.FirstAncestorOrSelf<StatementSyntax>();
        if (convention.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>() != registration.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>()
            || convention.FirstAncestorOrSelf<LocalFunctionStatementSyntax>() != registration.FirstAncestorOrSelf<LocalFunctionStatementSyntax>()
            || ConditionalBranches(convention, declaration).Except(ConditionalBranches(registration, mapping)).Any())
        {
            return false;
        }

        return declaration == mapping || StatementsRunWith(declaration!, mapping!, scope)
            || scope is not null && BoundStatementsRunWith(declaration!, mapping!, scope);
    }

    private bool BoundStatementsRunWith(StatementSyntax declaration, StatementSyntax mapping, MappingScope scope)
    {
        if (declaration.Parent is SwitchSectionSyntax section && StatementsRunWith(declaration, mapping, scope, section, section.Statements))
        {
            return true;
        }

        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var boundDeclaration = OutermostSelectedStatement(declaration, scope, model);
        var boundMapping = OutermostSelectedStatement(mapping, scope, model);
        return boundDeclaration == boundMapping || StatementsRunWith(boundDeclaration, boundMapping, scope);
    }

    private bool StatementsRunWith(StatementSyntax declaration, StatementSyntax mapping, MappingScope? scope) =>
        declaration.Parent is BlockSyntax block && StatementsRunWith(declaration, mapping, scope, block, block.Statements);

    private bool StatementsRunWith(StatementSyntax declaration, StatementSyntax mapping, MappingScope? scope, SyntaxNode container,
        SyntaxList<StatementSyntax> siblings)
    {
        if (mapping.AncestorsAndSelf().OfType<StatementSyntax>().FirstOrDefault(statement => statement.Parent == container) is not { } containingMapping)
        {
            return false;
        }

        var declarationIndex = siblings.IndexOf(declaration);
        var mappingIndex = siblings.IndexOf(containingMapping);
        var nested = containingMapping != mapping;
        if (nested && declarationIndex >= mappingIndex)
        {
            return false;
        }

        var first = Math.Min(declarationIndex, mappingIndex);
        var last = Math.Max(declarationIndex, mappingIndex);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        var flow = model.AnalyzeControlFlow(siblings[first], siblings[last])!;
        return IsContinuousRegion(flow, nested, siblings[last],
            scope is null ? null : exit => IsReachableMappingExit(container, exit, scope, model));
    }

    internal static bool IsContinuousRegion(ControlFlowAnalysis flow, bool nested, StatementSyntax? finalStatement = null,
        Func<SyntaxNode, bool>? isReachableExit = null)
    {
        if (!flow.Succeeded || !flow.EntryPoints.IsEmpty)
        {
            return false;
        }

        return nested || flow.EndPointIsReachable && flow.ExitPoints.All(exit => isReachableExit is not null && !isReachableExit(exit))
            || finalStatement is ReturnStatementSyntax && flow.ExitPoints.SequenceEqual([finalStatement]);
    }

    private static IEnumerable<SyntaxNode> ConditionalBranches(SyntaxNode expression, SyntaxNode? boundary)
    {
        for (var node = expression; node != boundary && node.Parent is { } parent; node = parent)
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
}
