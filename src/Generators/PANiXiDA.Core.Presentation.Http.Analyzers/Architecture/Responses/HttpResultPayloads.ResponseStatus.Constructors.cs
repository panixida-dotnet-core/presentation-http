using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

internal sealed partial class HttpResultPayloads
{
    private bool ConstructorInitializersSetStatus(ResponseScope scope, List<ResponseScope> inspected) => ConstructorStatusSites(scope)
        .Aggregate(false, (status, initializer) => ResponseStatusIn(initializer.Syntax, initializer.Syntax, initializer.Model, scope, inspected, status));

    private bool ConstructorInitializersMayRestoreOk(ResponseScope scope, List<ResponseScope> inspected) => ConstructorStatusSites(scope)
        .Any(initializer => MayRestoreOkIn(initializer.Syntax, initializer.Syntax, null, initializer.Model, scope, inspected));

    private IEnumerable<(SyntaxNode Syntax, SemanticModel Model)> ConstructorStatusSites(ResponseScope scope) =>
        HttpOperations.ConstructorInitializers(scope.Method, symbols.Compilation, cancellationToken)
            .Select(initializer => (initializer.Syntax, initializer.SemanticModel!));
}
