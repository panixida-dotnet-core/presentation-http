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
        if (selected is not null)
        {
            return ResponseStatusInSection(selected, model, scope, inspected, beforeSections);
        }

        var capturesFaults = CapturesUnobservedFaults(scope);
        return (beforeSections || IsExhaustiveResponseSwitch(selection, model)) && selection.Sections.All(section =>
            !capturesFaults && SectionExitsBeforeResponse(section, returnSite, model)
            || ResponseStatusInSection(section, model, scope, inspected, beforeSections));
    }

    private bool ResponseStatusInSection(SwitchSectionSyntax section, SemanticModel model, ResponseScope scope,
        List<ResponseScope> inspected, bool nonOk) => ResponseNodes(section).OfType<GotoStatementSyntax>().Any()
        ? nonOk && SwitchJumpsPreserveStatus(section, (SwitchStatementSyntax)section.Parent!, model, scope, inspected, [])
        : ResponseStatusIn(section, section, model, scope, inspected, nonOk);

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

    private SwitchSectionSyntax? SelectedResponseSection(SwitchStatementSyntax selection, SyntaxNode? returnSite, SemanticModel model, ResponseScope scope)
    {
        if (returnSite?.SyntaxTree == selection.SyntaxTree && selection.Sections.FirstOrDefault(section => section.Span.Contains(returnSite.Span)) is { } returned)
        {
            return returned;
        }

        if (ResponseCondition(selection.Expression, model, scope) is not { } value
            || selection.Sections.SelectMany(section => section.Labels).Any(label => label is not (CaseSwitchLabelSyntax or DefaultSwitchLabelSyntax)))
        {
            return null;
        }

        SwitchSectionSyntax? fallback = null;
        foreach (var section in selection.Sections)
        {
            if (HasBooleanResponseCase(section, value, model))
            {
                return section;
            }

            if (HasDefaultResponseCase(section))
            {
                fallback = section;
            }
        }

        return fallback;
    }

    private bool IsExhaustiveResponseSwitch(SwitchStatementSyntax selection, SemanticModel model) => selection.Sections.Any(HasDefaultResponseCase)
        || HttpSymbols.Same(model.GetTypeInfo(selection.Expression, cancellationToken).Type, model.Compilation.GetSpecialType(SpecialType.System_Boolean))
            && selection.Sections.Any(section => HasBooleanResponseCase(section, true, model))
            && selection.Sections.Any(section => HasBooleanResponseCase(section, false, model));

    private static bool HasDefaultResponseCase(SwitchSectionSyntax section) => section.Labels.OfType<DefaultSwitchLabelSyntax>().Any();

    private bool HasBooleanResponseCase(SwitchSectionSyntax section, bool match, SemanticModel model) => section.Labels.OfType<CaseSwitchLabelSyntax>()
        .Any(label => model.GetConstantValue(label.Value, cancellationToken).Value is bool value && value == match);

    private static bool SectionExitsBeforeResponse(SwitchSectionSyntax section, SyntaxNode? returnSite, SemanticModel model)
    {
        return section.Statements.Count > 0 && ExitsBeforeResponse(
            model.AnalyzeControlFlow(section.Statements[0], section.Statements[section.Statements.Count - 1]), section, returnSite);
    }
}
