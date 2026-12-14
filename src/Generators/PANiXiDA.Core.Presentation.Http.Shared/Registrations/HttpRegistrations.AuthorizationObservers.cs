using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Shared.Registrations;

internal sealed partial class HttpRegistrations
{
    private SyntaxNode? BlockingMappingObservation(MappingScope caller, IInvocationOperation invocation) => BlockingCandidates(caller)
        .Where(candidate => RunsWith(candidate.Syntax, invocation.Syntax) && !FaultMayContinueMapping(candidate.Syntax, caller)
            && ObservesAt(candidate, invocation))
        .Select(candidate => candidate.Syntax).FirstOrDefault();

    private IEnumerable<ScopedOperation> BlockingCandidates(MappingScope scope)
    {
        var declaration = MappingDeclaration(scope);
        var model = symbols.Compilation.GetSemanticModel(declaration.SyntaxTree);
        return HttpOperations.ExecutableNodes(declaration).Where(node => node is InvocationExpressionSyntax or MemberAccessExpressionSyntax)
            .Select(node => model.GetOperation(node, cancellationToken)).OfType<IOperation>().Select(operation => new ScopedOperation(scope, operation));
    }

    private bool ObservesAt(ScopedOperation observation, IInvocationOperation invocation)
    {
        var scope = observation.Scope;
        var task = HttpOperations.BlockingTask(observation.Operation, symbols.Compilation, operand => BoundMappingOperand(scope, operand), cancellationToken);
        return ObservesMappingTask(task, invocation, scope) || observation.Operation is IInvocationOperation call
            && FaultSources(scope, call).Any(helper => ObservesOnEntry(helper, invocation));
    }

    private bool ObservesOnEntry(MappingScope helper, IInvocationOperation invocation) =>
        !helper.Alternative && !HttpSymbols.MethodImplementation(helper.Method).IsAsync && BlockingCandidates(helper).Any(observation =>
            RunsOnEntry(observation) && !FaultMayContinueMapping(observation.Syntax, helper) && ObservesAt(observation, invocation)
            && !MappingCanFaultBefore(observation, registration: null));
}
