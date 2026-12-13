using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string PageOk = "TypedResults.Ok((PaginationResult<string>)null!)";
    private const string OtherOk = "TypedResults.Ok(42)";

    [Theory(DisplayName = "Only reachable returns establish the registered pagination response")]
    [InlineData("if (false) return " + OtherOk + "; return " + PageOk + ";", false)]
    [InlineData("if (false) return " + PageOk + "; return TypedResults.NotFound();", true)]
    [InlineData("return true ? " + PageOk + " : " + OtherOk + ";", false)]
    [InlineData("return false ? " + PageOk + " : " + OtherOk + ";", true)]
    public async Task PaginationUsesReachableReturns(string body, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle)
                .Produces<PaginationResult<string>>();

            private static async Task<IResult> Handle([AsParameters] PaginationParameters paging)
            {
                await Task.CompletedTask;
                {{body}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "Pagination examines every statically selected mapped delegate")]
    [InlineData("UseFirst ? Good : Alternative", PageOk, false)]
    [InlineData("UseFirst ? Good : Alternative", OtherOk, true)]
    [InlineData("UseFirst switch { true => Good, _ => Alternative }", PageOk, false)]
    [InlineData("UseFirst switch { true => Good, _ => Alternative }", OtherOk, true)]
    [InlineData("UseFirst ? Good : SelectHandler()", PageOk, false)]
    [InlineData("true ? Good : Alternative", OtherOk, false)]
    [InlineData("false ? Good : Alternative", OtherOk, true)]
    public async Task PaginationFromSelectedHandler(string selection, string alternative, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, SelectHandler())
                .Produces<PaginationResult<string>>();

            private static bool UseFirst => Environment.TickCount > 0;
            private static Func<PaginationParameters, Task<IResult>> SelectHandler() => {{selection}};
            private static Task<IResult> Good(PaginationParameters paging) => Task.FromResult<IResult>({{PageOk}});
            private static Task<IResult> Alternative(PaginationParameters paging) => Task.FromResult<IResult>({{alternative}});
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "A runtime delegate reports mismatches proven by its signature and metadata")]
    [InlineData("PaginationParameters", "IResult", ".Produces<PaginationResult<string>>()", false)]
    [InlineData("PaginationParameters", "IResult", "", true)]
    [InlineData("string", "IResult", ".Produces<PaginationResult<string>>()", true)]
    [InlineData("PaginationParameters", "Ok<string>", ".Produces<PaginationResult<string>>()", true)]
    [InlineData("PaginationParameters", "Ok<PaginationResult<string>>", ".Produces<PaginationResult<string>>()", false)]
    public async Task PaginationFromRuntimeDelegate(string input, string output, string produces, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, RuntimeHandler){{produces}};

            private static Func<{{input}}, Task<{{output}}>> RuntimeHandler => throw new InvalidOperationException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Fact(DisplayName = "Opaque delegate factories are checked only when their contracts establish a mismatch")]
    public async Task PaginationWithOpaqueFactories()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet("/opaque", Untyped());
                builder.MapGet("/generic-method", Generic<string>());
                builder.MapGet("/generic-type", Factory<string>.Create());
                builder.MapGet("/virtual", new DerivedFactory().Create());
                Register(builder, Untyped());
            }

            private static void Register<T>(EndpointMapBuilder builder, T handler) where T : Delegate =>
                builder.MapGet("/type-parameter", handler);

            private static Delegate Untyped() => Generic<string>();
            private static Func<PaginationParameters, Task<IResult>> Generic<T>() => throw new NotImplementedException();
            private static class Factory<T>
            {
                internal static Func<PaginationParameters, Task<IResult>> Create() => throw new NotImplementedException();
            }
            private class BaseFactory
            {
                internal virtual Func<PaginationParameters, Task<IResult>> Create() => throw new NotImplementedException();
            }
            private sealed class DerivedFactory : BaseFactory;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(3);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PHTTP017");
    }
}
