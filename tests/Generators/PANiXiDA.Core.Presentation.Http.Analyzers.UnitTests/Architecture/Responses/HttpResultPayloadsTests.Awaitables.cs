namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Responses;

public sealed partial class HttpResultPayloadsTests
{
    [Theory(DisplayName = "A ValueTask exposes its value, task or known result type")]
    [InlineData("ValueTask<IResult>", "new(TypedResults.Ok(1))", "int|True|True")]
    [InlineData("ValueTask<IResult>", "new(Task.FromResult<IResult>(TypedResults.Ok(1)))", "int|True|True")]
    [InlineData("ValueTask<IResult>", "new()", null)]
    [InlineData("ValueTask<Ok<int>>", "new(Source, 0)", "int|True|True")]
    public async Task ValueTaskConstruction(string signature, string expression, string? payload)
    {
        var result = await ReadPayloadsAsync($$"""
            sealed class Sample
            {
                static System.Threading.Tasks.Sources.IValueTaskSource<Ok<int>> Source => throw new NotImplementedException();
                static {{signature}} Handle() => {{expression}};
            }
            """);

        result.ShouldBe(payload is null ? [] : [payload]);
    }

    [Fact(DisplayName = "A method called ConfigureAwait on another type keeps its own payload")]
    public async Task ForeignConfigureAwait()
    {
        var result = await ReadPayloadsAsync("""
            sealed class Sample
            {
                static async Task<IResult> Handle() => await new Awaiter().ConfigureAwait(false);
                sealed class Awaiter
                {
                    public Task<Ok<int>> ConfigureAwait(bool _) => Task.FromResult(TypedResults.Ok(1));
                }
            }
            """);

        result.ShouldBe(["int|True|True"]);
    }

    [Fact(DisplayName = "A reassigned typed result still exposes its payload type")]
    public async Task ReassignedTypedResult()
    {
        var result = await ReadPayloadsAsync("""
            sealed class Sample
            {
                static IResult Handle()
                {
                    var result = TypedResults.Ok(1);
                    result = TypedResults.Ok(2);
                    return result;
                }
            }
            """);

        result.ShouldBe(["int|True|True"]);
    }

    [Fact(DisplayName = "Converting a typed result into a framework union preserves its payload")]
    public async Task ConvertedResultUnion()
    {
        var result = await ReadPayloadsAsync("""
            sealed class Sample
            {
                static Results<Ok<int>, NotFound> Handle() => TypedResults.Ok(1);
            }
            """);

        result.ShouldBe(["int|True|True"]);
    }
}
