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

            private static async Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting)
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
    [InlineData("UseFirst ? Good : SelectHandler()", PageOk, true)]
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
            private static Func<PaginationParameters, SortingParameters, Task<IResult>> SelectHandler() => {{selection}};
            private static Task<IResult> Good(PaginationParameters paging, SortingParameters sorting) => Task.FromResult<IResult>({{PageOk}});
            private static Task<IResult> Alternative(PaginationParameters paging, SortingParameters sorting) => Task.FromResult<IResult>({{alternative}});
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "Pagination resolves bound choices of mapped handlers, return values and success callbacks")]
    [InlineData("true", 0)]
    [InlineData("false", 3)]
    [InlineData("Environment.TickCount > 0", 3)]
    public async Task PaginationFromBoundChoices(string condition, int missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet("/handler", ChooseHandler({{condition}})).Produces<PaginationResult<string>>();
                builder.MapGet("/result", ChooseResult({{condition}})).Produces<PaginationResult<string>>();
                builder.MapGet("/callback", ChooseCallback({{condition}})).Produces<PaginationResult<string>>();
            }

            private static Func<PaginationParameters, SortingParameters, IResult> ChooseHandler(bool select) => select ? Good : Wrong;
            private static Func<PaginationParameters, SortingParameters, IResult> ChooseResult(bool select) => (paging, sorting) => select ? Good(paging, sorting) : Wrong(paging, sorting);
            private static Func<PaginationParameters, SortingParameters, IResult> ChooseCallback(bool select) => (paging, sorting) =>
                Result.Success(Page()).ToHttpResult(onSuccess: select ? Match : Mismatch);

            private static IResult Good(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok(Page());
            private static IResult Wrong(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok(1);
            private static IResult Match(PaginationResult<string> page) => TypedResults.Ok(page);
            private static IResult Mismatch(PaginationResult<string> page) => TypedResults.Ok(1);
            private static PaginationResult<string> Page() => throw new NotImplementedException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(missing);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PHTTP017");
    }

    [Theory(DisplayName = "Pagination excludes switch branches ruled out by bound selectors and guards")]
    [InlineData("true", "true", 0)]
    [InlineData("true", "false", 3)]
    [InlineData("false", "true", 3)]
    [InlineData("Environment.TickCount > 0", "true", 3)]
    [InlineData("true", "Environment.TickCount > 0", 3)]
    public async Task PaginationFromBoundSwitchChoices(string selector, string guard, int missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet("/handler", ChooseHandler({{selector}}, {{guard}})).Produces<PaginationResult<string>>();
                builder.MapGet("/result", ChooseResult({{selector}}, {{guard}})).Produces<PaginationResult<string>>();
                builder.MapGet("/callback", ChooseCallback({{selector}}, {{guard}})).Produces<PaginationResult<string>>();
            }

            private static Func<PaginationParameters, SortingParameters, IResult> ChooseHandler(bool select, bool include) => select switch
            {
                true when include => Good,
                _ => Wrong
            };

            private static Func<PaginationParameters, SortingParameters, IResult> ChooseResult(bool select, bool include) => (paging, sorting) => select switch
            {
                true when include => Good(paging, sorting),
                _ => Wrong(paging, sorting)
            };

            private static Func<PaginationParameters, SortingParameters, IResult> ChooseCallback(bool select, bool include) => (paging, sorting) =>
                Result.Success(Page()).ToHttpResult(onSuccess: select switch
                {
                    true when include => Match,
                    _ => Mismatch
                });

            private static IResult Good(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok(Page());
            private static IResult Wrong(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok(1);
            private static IResult Match(PaginationResult<string> page) => TypedResults.Ok(page);
            private static IResult Mismatch(PaginationResult<string> page) => TypedResults.Ok(1);
            private static PaginationResult<string> Page() => throw new NotImplementedException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(missing);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PHTTP017");
    }

    [Theory(DisplayName = "Bound statement conditions determine which handler factory returns can execute")]
    [InlineData("true", "if (select) return Good; return Wrong;", false)]
    [InlineData("false", "if (select) return Good; return Wrong;", true)]
    [InlineData("Environment.TickCount > 0", "if (select) return Good; return Wrong;", true)]
    [InlineData("true", "if (select) { if (select) return Good; } return Wrong;", false)]
    [InlineData("true", "if (select) { GC.KeepAlive(select); } else return Wrong; return Good;", false)]
    [InlineData("false", "if (select) return Wrong; else return Good;", false)]
    [InlineData("true", "if (select) { return Good; } else { return Wrong; }", false)]
    [InlineData("true", "switch (select) { case true: return Good; default: return Wrong; }", false)]
    [InlineData("false", "switch (select) { case true: return Good; default: return Wrong; }", true)]
    [InlineData("true", "if (select) goto UseWrong; return Good; UseWrong: return Wrong;", true)]
    public async Task PaginationFromBoundReturnStatements(string selection, string body, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Choose({{selection}}))
                .Produces<PaginationResult<string>>();

            private static Func<PaginationParameters, SortingParameters, IResult> Choose(bool select)
            {
                {{body}}
            }

            private static IResult Good(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            private static IResult Wrong(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok(1);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "A bound negated condition selects the actual handler returned by its factory")]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("Environment.TickCount > 0", true)]
    public async Task PaginationFromNegatedHandlerCondition(string selection, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Choose({{selection}}))
                .Produces<PaginationResult<string>>();

            private static Func<PaginationParameters, SortingParameters, IResult> Choose(bool select) => !select ? Good : Wrong;
            private static IResult Good(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            private static IResult Wrong(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok(1);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "A delegate signature alone does not resolve a runtime handler")]
    [InlineData("PaginationParameters", "IResult", ".Produces<PaginationResult<string>>()")]
    [InlineData("PaginationParameters", "IResult", "")]
    [InlineData("string", "IResult", ".Produces<PaginationResult<string>>()")]
    [InlineData("PaginationParameters", "Ok<string>", ".Produces<PaginationResult<string>>()")]
    [InlineData("PaginationParameters", "Ok<PaginationResult<string>>", ".Produces<PaginationResult<string>>()")]
    public async Task PaginationFromRuntimeDelegate(string input, string output, string produces)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, RuntimeHandler){{produces}};

            private static Func<{{input}}, Task<{{output}}>> RuntimeHandler => throw new InvalidOperationException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PHTTP017");
        diagnostic.GetMessage().ShouldContain("Resolve the handler");
    }

    [Fact(DisplayName = "Registrations with opaque delegate factories need resolvable targets")]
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
            private static Func<PaginationParameters, SortingParameters, Task<IResult>> Generic<T>() => throw new NotImplementedException();
            private static class Factory<T>
            {
                internal static Func<PaginationParameters, SortingParameters, Task<IResult>> Create() => throw new NotImplementedException();
            }
            private class BaseFactory
            {
                internal virtual Func<PaginationParameters, SortingParameters, Task<IResult>> Create() => throw new NotImplementedException();
            }
            private sealed class DerivedFactory : BaseFactory;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(5);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PHTTP017" && diagnostic.GetMessage().Contains("Resolve the handler", StringComparison.Ordinal));
    }
}
