using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Analyzers.Architecture.Responses;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Responses;

public sealed partial class HttpResultPayloadsTests
{
    [Theory(DisplayName = "Typed result fallbacks distinguish casts, unknown payloads and ordinary result construction")]
    [InlineData("static IResult Handle() => (Ok<int>)null!;", null)]
    [InlineData("static IResult Handle() => new Custom();", null)]
    [InlineData("static IResult Handle() => (Ok<int>)Opaque();", "int|True|True")]
    [InlineData("static int[] Handle() => ReadArray();", null)]
    [InlineData("static IResult Handle() => TypedResults.Ok<dynamic>(new object());", "dynamic|True|True")]
    [InlineData("static async Task<IResult> Handle() => await Cached;", "int|True|True")]
    [InlineData("static IResult Handle() => Fake.ToHttpResult();", "int|True|True")]
    [InlineData("static IResult Handle() => Fake.FromResult();", "int|True|True")]
    [InlineData("static void Handle() { return; }", null)]
    [InlineData("static int Handle() => 42;", null)]
    [InlineData("static IResult Handle() => throw new NotSupportedException();", null)]
    [InlineData("static IResult Handle() => default(Result).ToHttpResult(onSuccess: TypedResults.NotFound);", null)]
    [InlineData("static IResult Handle() => default(Result<Microsoft.AspNetCore.Mvc.ProblemDetails>).ToHttpResult(onSuccess: TypedResults.Problem);", "Microsoft.AspNetCore.Mvc.ProblemDetails|False|False")]
    [InlineData("static extern IResult Handle();", null)]
    public async Task NonFactoryResults(string handler, string? expected)
    {
        var result = await ReadPayloadsAsync($$"""
            sealed class Sample
            {
                {{handler}}
                static IResult Opaque() => TypedResults.Ok(1);
                static Task<Ok<int>> Cached => Task.FromResult(TypedResults.Ok(1));
                static int[] ReadArray() => [1];
                sealed class Custom : IResult
                {
                    public Task ExecuteAsync(HttpContext context) => Task.CompletedTask;
                }
                static class Fake
                {
                    public static IResult ToHttpResult() => TypedResults.Ok(1);
                    public static IResult FromResult() => TypedResults.Ok(1);
                }
            }
            """);

        result.ShouldBe(expected is null ? [] : [expected]);
    }

    [Theory(DisplayName = "An open generic handler keeps its type parameter and a closed handler substitutes it")]
    [InlineData(false, "T|True|True")]
    [InlineData(true, "int|True|True")]
    public async Task GenericHandlerBinding(bool closed, string expected)
    {
        var result = await ReadPayloadsAsync("""
            sealed class Sample
            {
                static IResult Handle<T>() => TypedResults.Ok(default(T)!);
            }
            """, closed);

        result.ShouldBe([expected]);
    }

    [Fact(DisplayName = "A nested helper substitutes generic arguments declared by its containing type")]
    public async Task BindingFromOuterType()
    {
        var result = await ReadPayloadsAsync("""
            sealed class Sample
            {
                static IResult Handle() => Outer<int>.Inner.Read();
                public sealed class Outer<T>
                {
                    public static class Inner
                    {
                        public static IResult Read() => TypedResults.Ok(default(T)!);
                    }
                }
            }
            """);

        result.ShouldBe(["int|True|True"]);
    }

    [Fact(DisplayName = "A local result helper inherits the type argument of its enclosing method")]
    public async Task BindingFromEnclosingMethod()
    {
        var result = await ReadPayloadsAsync("""
            sealed class Sample
            {
                static IResult Handle() => Read<int>();
                static IResult Read<T>()
                {
                    return Local();
                    IResult Local() => TypedResults.Ok(default(T)!);
                }
            }
            """);

        result.ShouldBe(["int|True|True"]);
    }

    [Fact(DisplayName = "A type parameter is never substituted from an unrelated generic owner with the same parameter name")]
    public async Task BindingExcludesUnrelatedTypes()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("GenericScope.cs", """
            static class First<T>;
            static class Second<T> { public static void Handle() { } }
            """);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var parameter = compilation.GetTypeByMetadataName("First`1")!.TypeParameters.ShouldHaveSingleItem();
        var method = compilation.GetTypeByMetadataName("Second`1")!.GetMembers("Handle").OfType<IMethodSymbol>().ShouldHaveSingleItem();

        HttpResultPayloads.FindTypeArgument(parameter, method).ShouldBeNull();
    }
}
