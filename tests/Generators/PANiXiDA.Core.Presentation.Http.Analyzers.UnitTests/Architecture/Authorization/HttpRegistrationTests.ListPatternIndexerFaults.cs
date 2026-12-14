using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string ThrowListAccessor = "throw new InvalidOperationException()";

    [Theory(DisplayName = "A list pattern only inspects an element when its pattern can use the indexer")]
    [InlineData("_ = new Validator() is [0];", "1", "int", true)]
    [InlineData("_ = new Validator() is [0];", "1", "Index", true)]
    [InlineData("_ = new Validator() is [0];", "0", "int", false)]
    [InlineData("_ = new Validator() is [0];", "2", "int", false)]
    [InlineData("_ = new Validator() is [0];", "Environment.TickCount", "int", true)]
    [InlineData("_ = new Validator() is [0, ..];", "2", "int", true)]
    [InlineData("_ = new Validator() is [0, ..];", "0", "int", false)]
    [InlineData("_ = new Validator() is [];", "1", "int", false)]
    [InlineData("_ = new Validator() is [_];", "1", "int", false)]
    [InlineData("_ = new Validator() is [var _];", "1", "int", false)]
    [InlineData("_ = new Validator() is [var element];", "1", "int", true)]
    [InlineData("_ = ((Validator?)null) is [0];", "1", "int", false)]
    [InlineData("_ = new[] { 0 } is [0];", "1", "int", false)]
    [InlineData("_ = new System.Collections.Generic.List<int>() is [0];", "1", "int", false)]
    [InlineData("switch (new Validator()) { case [0]: break; }", "1", "int", true)]
    [InlineData("switch (new Validator()) { case [0] when enabled: break; }", "1", "int", true)]
    [InlineData("switch ((Validator?)null) { case [0]: break; }", "1", "int", false)]
    [InlineData("_ = new Validator() switch { [0] when enabled => 1, _ => 0 };", "1", "int", true)]
    [InlineData("_ = ((Validator?)null) switch { [0] => 1, _ => 0 };", "1", "int", false)]
    public async Task AuthorizationAfterListPatternIndexer(string usePattern, string length, string indexType, bool missing)
    {
        await AssertListAccessAuthorization(usePattern, length, $$"""
            public int this[{{indexType}} index] => {{ThrowListAccessor}};
            """, missing);
    }

    [Theory(DisplayName = "A captured slice uses the selected range indexer or Slice method")]
    [InlineData("[.. var captured]", "0", "public Validator Slice(int start, int length)", true)]
    [InlineData("[.. var captured]", "0", "public Validator this[Range range]", true)]
    [InlineData("[0, .. var captured]", "0", "public Validator Slice(int start, int length)", false)]
    [InlineData("[.. _]", "0", "public Validator Slice(int start, int length)", false)]
    [InlineData("[.. var _]", "0", "public Validator Slice(int start, int length)", false)]
    [InlineData("[.. []]", "0", "public Validator Slice(int start, int length)", false)]
    [InlineData("[.. var captured]", "0", "", false)]
    public async Task AuthorizationAfterListSliceCapture(string pattern, string length, string accessor, bool missing)
    {
        var member = accessor.Length == 0 ? "public Validator Slice(int start, int length) => this;" : $"{accessor} => {ThrowListAccessor};";
        await AssertListAccessAuthorization($"_ = new Validator() is {pattern};", length, $"public int this[int index] => 0;\n{member}", missing);
    }

    private static async Task AssertListAccessAuthorization(string usePattern, string length, string members, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route, enabled: false);
                }
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route, bool enabled)
            {
                {{usePattern}}
                route.RequireAuthorization();
            }

            private sealed class Validator
            {
                public int Length => {{length}};
                {{members}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
