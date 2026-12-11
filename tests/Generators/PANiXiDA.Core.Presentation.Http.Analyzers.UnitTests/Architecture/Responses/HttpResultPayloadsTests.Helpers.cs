namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Responses;

public sealed partial class HttpResultPayloadsTests
{
    [Theory(DisplayName = "Payload type arguments are resolved at the call site")]
    [InlineData("TypedResults.Ok(default(T)!)", "int|True|True")]
    [InlineData("TypedResults.Ok(Array.Empty<T>())", "int[]|True|True")]
    [InlineData("TypedResults.Ok(new Container<T>.Wrapper<string>())", "Sample.Container<int>.Wrapper<string>|True|True")]
    [InlineData("TypedResults.Ok(new Container<T>.Item())", "Sample.Container<int>.Item|True|True")]
    public async Task ConstructedPayload(string expression, string expected)
    {
        var result = await ReadPayloadsAsync($$"""
            sealed class Sample
            {
                static IResult Handle() => Helper<int>();
                static IResult Helper<T>() => {{expression}};
                public sealed class Container<T>
                {
                    public sealed class Wrapper<TValue>;
                    public sealed class Item;
                }
            }
            """);

        result.ShouldBe([expected]);
    }

    [Theory(DisplayName = "A potentially overridden result helper does not determine the handler payload")]
    [InlineData("public virtual IResult Get() => TypedResults.Ok(1);")]
    [InlineData("public abstract IResult Get();")]
    [InlineData("public override IResult Get() => TypedResults.Ok(1);")]
    public async Task OverridableHelpers(string helper)
    {
        var result = await ReadPayloadsAsync($$"""
            sealed class Sample
            {
                static IResult Handle(Helper helper) => helper.Get();
                abstract class Base { public virtual IResult Get() => TypedResults.Ok(2); }
                abstract class Helper : Base { {{helper}} }
            }
            """);

        result.ShouldBeEmpty();
    }

    [Theory(DisplayName = "A sealed result implementation can supply a payload")]
    [InlineData("sealed class Helper : Base { public override IResult Get() => TypedResults.Ok(1); }")]
    [InlineData("class Helper : Base { public sealed override IResult Get() => TypedResults.Ok(1); }")]
    public async Task SealedHelpers(string helper)
    {
        var result = await ReadPayloadsAsync($$"""
            sealed class Sample
            {
                static IResult Handle(Helper helper) => helper.Get();
                abstract class Base { public abstract IResult Get(); }
                {{helper}}
            }
            """);

        result.ShouldBe(["int|True|True"]);
    }
}
