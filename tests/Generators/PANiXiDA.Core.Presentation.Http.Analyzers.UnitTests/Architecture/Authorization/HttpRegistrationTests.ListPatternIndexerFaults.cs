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
}
