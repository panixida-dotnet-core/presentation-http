using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "The returned handler reads the callback captured from the factory invocation")]
    [InlineData("Handle", PageOk, false)]
    [InlineData("Handle", OtherOk, true)]
    [InlineData("Inner(Handle)", PageOk, false)]
    [InlineData("Inner(Handle)", OtherOk, true)]
    [InlineData("Wrap(Handle)", PageOk, false)]
    [InlineData("Wrap(Handle)", OtherOk, true)]
    [InlineData("(paging, sorting) => " + PageOk, PageOk, false)]
    [InlineData("DynamicHandler", PageOk, true)]
    [InlineData("UseFirst ? Handle : Alternate", PageOk, false)]
    [InlineData("UseFirst ? Handle : Alternate", OtherOk, true)]
    [InlineData("true ? Handle : Alternate", OtherOk, true)]
    [InlineData("false ? Handle : Alternate", OtherOk, false)]
    [InlineData("UseFirst switch { true => Handle, _ => Alternate }", PageOk, false)]
    [InlineData("UseFirst switch { true => Handle, _ => Alternate }", OtherOk, true)]
    public async Task PaginationInForwardingHandler(string handler, string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Wrap({{handler}})).Produces<PaginationResult<string>>();

            private static Func<PaginationParameters, SortingParameters, IResult> Wrap(Func<PaginationParameters, SortingParameters, IResult> next) =>
                (paging, sorting) => next(paging, sorting);

            private static Func<PaginationParameters, SortingParameters, IResult> Inner(Func<PaginationParameters, SortingParameters, IResult> next) =>
                (paging, sorting) => next(paging, sorting);

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => {{result}};
            private static IResult Alternate(PaginationParameters paging, SortingParameters sorting) => {{PageOk}};
            private static Func<PaginationParameters, SortingParameters, IResult> DynamicHandler => Handle;
            private static bool UseFirst => Environment.TickCount > 0;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
        if (invalid)
        {
            diagnostics.ShouldHaveSingleItem().GetMessage().ShouldContain("the mapped handler");
        }
    }

    [Fact(DisplayName = "Recursive invocations of a bound handler terminate while preserving its nonrecursive result")]
    public async Task RecursivePaginationHandler()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting)
            {
                Func<PaginationParameters, SortingParameters, IResult> recurse = Handle;

                return Environment.TickCount > 0
                    ? recurse(paging, sorting)
                    : TypedResults.Ok((PaginationResult<string>)null!);
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Each selected mapped handler retains the bindings of its own factory call")]
    [InlineData("UseFirst ? Wrap(Handle) : Wrap(Alternate)", PageOk, false)]
    [InlineData("UseFirst ? Wrap(Handle) : Wrap(Alternate)", OtherOk, true)]
    [InlineData("UseFirst switch { true => Wrap(Handle), _ => Wrap(Alternate) }", PageOk, false)]
    [InlineData("UseFirst switch { true => Wrap(Handle), _ => Wrap(Alternate) }", OtherOk, true)]
    public async Task PaginationInSelectedFactoryHandler(string selection, string alternative, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, {{selection}}).Produces<PaginationResult<string>>();

            private static bool UseFirst => Environment.TickCount > 0;

            private static Func<PaginationParameters, SortingParameters, IResult> Wrap(Func<PaginationParameters, SortingParameters, IResult> next) =>
                (paging, sorting) => next(paging, sorting);

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => {{PageOk}};
            private static IResult Alternate(PaginationParameters paging, SortingParameters sorting) => {{alternative}};
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Captured conditions determine which statements return from a mapped handler")]
    [InlineData("true", "if (select) return " + PageOk + "; return " + OtherOk + ";", false)]
    [InlineData("false", "if (select) return " + PageOk + "; return " + OtherOk + ";", true)]
    [InlineData("Enabled", "if (select) return " + PageOk + "; return " + OtherOk + ";", true)]
    [InlineData("false", "if (!select) return " + PageOk + "; return " + OtherOk + ";", false)]
    [InlineData("true", "(select, _) = (false, 0); if (select) return " + PageOk + "; return " + OtherOk + ";", true)]
    [InlineData("true", "switch (select) { case true: return " + PageOk + "; } return " + OtherOk + ";", false)]
    [InlineData("false", "switch (select) { case true: return " + PageOk + "; } return " + OtherOk + ";", true)]
    [InlineData("true", "try { if (select) return " + PageOk + "; } finally { } return " + OtherOk + ";", false)]
    public async Task PaginationInBoundHandlerBranches(string argument, string statements, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, CreateHandler({{argument}})).Produces<PaginationResult<string>>();

            private static bool Enabled => Environment.TickCount > 0;

            private static Func<PaginationParameters, SortingParameters, IResult> CreateHandler(bool select) => (paging, sorting) =>
            {
                {{statements}}
            };
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Bound Boolean expressions select typed payloads and success callbacks")]
    [InlineData("false", "!select ? " + PageOk + " : " + OtherOk, false)]
    [InlineData("true", "!select ? " + PageOk + " : " + OtherOk, true)]
    [InlineData("Enabled", "!select ? " + PageOk + " : " + OtherOk, true)]
    [InlineData("false", "Result.Success((PaginationResult<string>)null!).ToHttpResult(onSuccess: !select ? Page : Other)", false)]
    [InlineData("true", "Result.Success((PaginationResult<string>)null!).ToHttpResult(onSuccess: !select ? Page : Other)", true)]
    public async Task PaginationInConditionalHandlerResults(string argument, string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, CreateHandler({{argument}})).Produces<PaginationResult<string>>();

            private static bool Enabled => Environment.TickCount > 0;

            private static Func<PaginationParameters, SortingParameters, IResult> CreateHandler(bool select) => (paging, sorting) => {{result}};

            private static IResult Page(PaginationResult<string> page) => TypedResults.Ok(page);
            private static IResult Other(PaginationResult<string> page) => {{OtherOk}};
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Pagination follows the fallback of a coalesced route or callback delegate")]
    [InlineData("optional ?? Handle", PageOk, false)]
    [InlineData("optional ?? Handle", OtherOk, true)]
    [InlineData("Wrap(optional)", PageOk, false)]
    [InlineData("Wrap(optional)", OtherOk, true)]
    public async Task PaginationWithCoalescedHandler(string handler, string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Func<PaginationParameters, SortingParameters, IResult>? optional = null;
                builder.MapGet(builder.Route, {{handler}}).Produces<PaginationResult<string>>();
            }

            private static Func<PaginationParameters, SortingParameters, IResult> Wrap(Func<PaginationParameters, SortingParameters, IResult>? next) =>
                (paging, sorting) => (next ?? Handle)(paging, sorting);

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => {{result}};
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Multiple factory returns retain the arguments of their actual call")]
    [InlineData("Wrap(Handle)", PageOk, false)]
    [InlineData("Wrap(Handle)", OtherOk, true)]
    [InlineData("Create()", PageOk, false)]
    [InlineData("Create()", OtherOk, true)]
    [InlineData("Outer(Wrap(Handle))", PageOk, false)]
    [InlineData("Outer(Wrap(Handle))", OtherOk, true)]
    [InlineData("create()", PageOk, false)]
    [InlineData("create()", OtherOk, true)]
    public async Task PaginationWithMultipleFactoryReturns(string handler, string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Func<Func<PaginationParameters, SortingParameters, IResult>> create = () =>
                {
                    if (Enabled) return Handle;
                    return (paging, sorting) => {{result}};
                };
                builder.MapGet(builder.Route, {{handler}}).Produces<PaginationResult<string>>();
            }

            private static bool Enabled => Environment.TickCount > 0;

            private static Func<PaginationParameters, SortingParameters, IResult> Create() => Wrap(Handle);

            private static Func<PaginationParameters, SortingParameters, IResult> Wrap(Func<PaginationParameters, SortingParameters, IResult> next)
            {
                if (Enabled) return (paging, sorting) => next(paging, sorting);
                return (paging, sorting) => next(paging, sorting);
            }

            private static Func<PaginationParameters, SortingParameters, IResult> Outer(Func<PaginationParameters, SortingParameters, IResult> next) =>
                (paging, sorting) => next(paging, sorting);

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => {{result}};
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }
}
