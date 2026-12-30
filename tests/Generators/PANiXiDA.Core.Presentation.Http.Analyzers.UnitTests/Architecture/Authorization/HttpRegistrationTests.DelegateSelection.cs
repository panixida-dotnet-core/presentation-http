using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A delegate invoked as the value of an assignment registers its route")]
    [InlineData("", true)]
    [InlineData(".RequireAuthorization()", false)]
    public async Task AssignedDelegateRegistration(string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action register;
                (register = () => builder.MapGet(builder.Route, TypedResults.NoContent){{authorization}})();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? ["PHTTP015"] : []);
    }

    private const string FirstRoute = """() => ((IEndpointRouteBuilder)builder).MapGet("/first", TypedResults.NoContent)""";
    private const string SecondRoute = """() => ((IEndpointRouteBuilder)builder).MapPost("/second", TypedResults.NoContent)""";
    private const string AllowedFirstRoute = FirstRoute + ".AllowAnonymous()";

    [Theory(DisplayName = "Invoked conditional and switch delegates check the selected registrations")]
    [InlineData("Enabled ? " + FirstRoute + " : " + SecondRoute, 2)]
    [InlineData("Enabled ? " + AllowedFirstRoute + " : " + SecondRoute, 1)]
    [InlineData("true ? " + AllowedFirstRoute + " : " + SecondRoute, 0)]
    [InlineData("false ? " + FirstRoute + " : " + SecondRoute, 1)]
    [InlineData("Enabled ? (Enabled ? " + FirstRoute + " : " + SecondRoute + ") : " + AllowedFirstRoute, 2)]
    [InlineData("Enabled switch { true => " + AllowedFirstRoute + ", _ => " + SecondRoute + " }", 1)]
    [InlineData("true switch { true => " + AllowedFirstRoute + ", _ => " + SecondRoute + " }", 0)]
    [InlineData("false switch { true => " + AllowedFirstRoute + ", _ => " + SecondRoute + " }", 1)]
    [InlineData("Choose(true, true)", 0)]
    [InlineData("Choose(true, false)", 1)]
    [InlineData("Choose(true, Enabled)", 1)]
    public async Task SelectedMappingDelegate(string selection, int expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action register = {{selection}};
                register();

                Action Choose(bool selected, bool include) => selected switch
                {
                    true when include => {{AllowedFirstRoute}},
                    _ => {{SecondRoute}}
                };
            }

            private static bool Enabled => Environment.TickCount > 0;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(expected);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == HttpDiagnosticIds.Authorization);
    }

    [Theory(DisplayName = "Caller metadata applies to each route returned by an alternative delegate")]
    [InlineData("Enabled ? first : second")]
    [InlineData("Enabled switch { true => first, _ => second }")]
    public async Task MetadataOnSelectedDelegateResult(string selection)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Func<RouteHandlerBuilder> first = () => builder.MapGet("/first", Handle);
                Func<RouteHandlerBuilder> second = () => builder.MapGet("/second", Handle);
                var register = {{selection}};
                register().AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static bool Enabled => Environment.TickCount > 0;
            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Policy for a previously mapped route must run on the selected delegate path")]
    [InlineData("Enabled ? () => route.AllowAnonymous() : () => { }", true)]
    [InlineData("true ? () => route.AllowAnonymous() : () => { }", false)]
    [InlineData("true switch { true => () => route.AllowAnonymous(), _ => () => { } }", false)]
    [InlineData("Enabled ? (true switch { true => () => route.AllowAnonymous(), _ => () => { } }) : () => { }", true)]
    public async Task ConditionalDelegatePolicy(string choice, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Action protect = {{choice}};
                protect();
            }

            private static bool Enabled => Environment.TickCount > 0;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "Conditional access resolves the delegate even when its result is used in a chain")]
    public async Task ConditionalAccessDelegateWithResult()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Func<RouteHandlerBuilder> register = () => builder.MapGet(builder.Route, TypedResults.NoContent);
                _ = register?.Invoke().ToString();
            }
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }

    [Theory(DisplayName = "Coalescing mapping delegates check the fallback only when it can run")]
    [InlineData("null", false, true)]
    [InlineData(AllowedFirstRoute, false, false)]
    [InlineData("Optional", false, true)]
    [InlineData("null", true, true)]
    public async Task CoalescingMappingDelegate(string left, bool alternative, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        const string coalesced = "optional ?? (() => ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent))";
        var selection = alternative ? $"Environment.TickCount > 0 ? ({coalesced}) : {AllowedFirstRoute}" : coalesced;
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Action? optional = {{left}};
                Action register = {{selection}};
                register();
            }

            private static Action? Optional => Environment.TickCount > 0 ? () => { } : null;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "A possible factory fallback cannot supply the policy of a route mapped before the call")]
    public async Task PolicyInOptionalFactory()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                Func<Action> create = RuntimeFactory ?? (() => () => route.AllowAnonymous());
                create()();
                Unrelated()();
            }

            private static Func<Action>? RuntimeFactory => null;
            private static Action Unrelated() => () => { };
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem().Id.ShouldBe(HttpDiagnosticIds.Authorization);
    }
}
