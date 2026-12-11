using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;
using PANiXiDA.Core.Presentation.Http.Shared.Symbols;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Responses;

public sealed partial class HttpResultPayloadsTests
{
    private static async Task<string[]> ReadPayloadsAsync(string source, bool closed = false)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Payloads.cs", source);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        compilation.GetDiagnostics(HttpWorkspace.Token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
        var handler = compilation.GetTypeByMetadataName("Sample")!.GetMembers("Handle").OfType<IMethodSymbol>().ShouldHaveSingleItem();
        if (closed)
        {
            handler = handler.Construct(compilation.GetSpecialType(SpecialType.System_Int32));
        }

        var payloads = new HttpResultPayloads(new HttpSymbols(compilation), HttpWorkspace.Token);

        return [.. payloads.ForHandler(handler, null)
            .Select(payload => $"{payload.Type?.ToDisplayString()}|{payload.IsHttpOk}|{payload.IsTypedOk}").Distinct()];
    }
}
