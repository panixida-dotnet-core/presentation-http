using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ResponseStatusAfterSwitch(SwitchStatementSyntax selection, SyntaxNode declaration, SyntaxNode? returnSite,
        SemanticModel model, ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        if (!IsResponseExpression(selection, declaration, returnSite, model, scope, required: true))
        {
            return nonOk && !MayRestoreOkIn(selection, declaration, returnSite, model, scope, inspected);
        }

        var beforeSections = ResponseStatusIn(selection.Expression, declaration, model, scope, inspected, nonOk);
        var selected = SelectedResponseSection(selection, returnSite, model, scope);
        if (selected.HasValue)
        {
            return selected.Value is { } section
                ? ResponseStatusInSection(section, model, scope, inspected, beforeSections, includeLabels: true) : beforeSections;
        }

        return ResponseSwitchPathsPreserveStatus(selection, returnSite, model, scope, inspected, beforeSections);
    }

    private bool ResponseSwitchPathsPreserveStatus(SwitchStatementSyntax selection, SyntaxNode? returnSite, SemanticModel model,
        ResponseScope scope, List<ResponseScope> inspected, bool nonOk)
    {
        var operation = (ISwitchOperation)model.GetOperation(selection, cancellationToken)!;
        var paths = HttpOperations.ReachableSwitchLabels(operation, operand => ResponseArgumentOrigin(operand, scope));
        foreach (var (section, _, guard) in paths)
        {
            nonOk = nonOk && (guard is null || !MayRestoreOkIn(guard.Syntax, selection, returnSite, model, scope, inspected));
            if (section is null)
            {
                if (guard is null && !nonOk && !CoversBothBooleanCases(selection, model))
                {
                    return false;
                }
            }
            else if (!ResponseSectionPreservesStatus((SwitchSectionSyntax)section.Syntax, returnSite, model, scope, inspected, nonOk))
            {
                return false;
            }
        }

        return true;
    }

    private bool ResponseSectionPreservesStatus(SwitchSectionSyntax section, SyntaxNode? returnSite, SemanticModel model, ResponseScope scope,
        List<ResponseScope> inspected, bool nonOk) => !CapturesUnobservedFaults(scope) && SectionExitsBeforeResponse(section, returnSite, model)
        || ResponseStatusInSection(section, model, scope, inspected, nonOk);

    private bool ResponseStatusInSection(SwitchSectionSyntax section, SemanticModel model, ResponseScope scope,
        List<ResponseScope> inspected, bool nonOk, bool includeLabels = false)
    {
        if (ResponseNodes(section).OfType<GotoStatementSyntax>().Any())
        {
            return nonOk && SwitchJumpsPreserveStatus(section, (SwitchStatementSyntax)section.Parent!, model, scope, inspected, []);
        }

        return includeLabels
            ? ResponseStatusIn(section, section, model, scope, inspected, nonOk)
            : section.Statements.Aggregate(nonOk, (status, statement) => ResponseStatusIn(statement, section, model, scope, inspected, status));
    }

    private bool SwitchJumpsPreserveStatus(SwitchSectionSyntax section, SwitchStatementSyntax selection, SemanticModel model,
        ResponseScope scope, List<ResponseScope> inspected, HashSet<SwitchSectionSyntax> visited)
    {
        return !visited.Add(section) || !MayRestoreOkIn(section, section, scope.ReturnSite, model, scope, inspected)
            && ResponseNodes(section).OfType<GotoStatementSyntax>()
                .Where(jump => IsResponseExpression(jump, section, scope.ReturnSite, model, scope, required: false))
                .All(jump => SwitchJumpTarget(jump, selection, model) is { } target
                    && SwitchJumpsPreserveStatus(target, selection, model, scope, inspected, visited));
    }

    private SwitchSectionSyntax? SwitchJumpTarget(GotoStatementSyntax jump, SwitchStatementSyntax selection, SemanticModel model)
    {
        var branch = model.GetOperation(jump, cancellationToken) as IBranchOperation;
        var target = branch?.Target.DeclaringSyntaxReferences.FirstOrDefault();
        return target is null ? null : selection.Sections.FirstOrDefault(section => section.Span.Contains(target.Span));
    }

    private bool CanSkipSwitchResponseWrite(SyntaxNode expression, SyntaxNode target, SemanticModel model, ResponseScope scope)
    {
        var section = expression.FirstAncestorOrSelf<SwitchSectionSyntax>();
        return section?.Parent is SwitchStatementSyntax selection
            && (section == target || !section.Span.Contains(target.Span))
            && ResponseNodes(section).OfType<BreakStatementSyntax>().Any(jump => jump.Span.End < expression.SpanStart
                && BreakExits(jump, selection) && IsResponseExpression(jump, section, expression, model, scope, required: false));
    }

    private Optional<SwitchSectionSyntax?> SelectedResponseSection(SwitchStatementSyntax selection, SyntaxNode? returnSite, SemanticModel model, ResponseScope scope)
    {
        if (returnSite?.SyntaxTree == selection.SyntaxTree && selection.Sections.FirstOrDefault(section => section.Span.Contains(returnSite.Span)) is { } returned)
        {
            return new Optional<SwitchSectionSyntax?>(returned);
        }

        if (selection.Sections.SelectMany(section => section.Labels).Any(label => label is not (CaseSwitchLabelSyntax or DefaultSwitchLabelSyntax)))
        {
            return default;
        }

        var operation = (ISwitchOperation)model.GetOperation(selection, cancellationToken)!;
        var selected = HttpOperations.SelectedConstantSwitchSection(operation, operand => ResponseArgumentOrigin(operand, scope));
        return selected.HasValue ? new Optional<SwitchSectionSyntax?>((SwitchSectionSyntax?)selected.Value?.Syntax) : default;
    }

    private bool CoversBothBooleanCases(SwitchStatementSyntax selection, SemanticModel model) =>
        HttpSymbols.Same(model.GetTypeInfo(selection.Expression, cancellationToken).Type, model.Compilation.GetSpecialType(SpecialType.System_Boolean))
        && selection.Sections.Any(section => HasBooleanResponseCase(section, true, model))
        && selection.Sections.Any(section => HasBooleanResponseCase(section, false, model));

    private bool HasBooleanResponseCase(SwitchSectionSyntax section, bool match, SemanticModel model) => section.Labels.OfType<CaseSwitchLabelSyntax>()
        .Any(label => Equals(model.GetConstantValue(label.Value, cancellationToken).Value, match));

    private static bool SectionExitsBeforeResponse(SwitchSectionSyntax section, SyntaxNode? returnSite, SemanticModel model)
    {
        return section.Statements.Count > 0 && ExitsBeforeResponse(
            model.AnalyzeControlFlow(section.Statements[0], section.Statements[section.Statements.Count - 1]), section, returnSite);
    }
}
