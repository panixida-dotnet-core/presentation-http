using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string FirstMapping = """builder.MapGet("/first", Handle)""";
    private const string SecondMapping = """builder.MapGet("/second", Handle)""";
    private const string RegisterWithMetadata = "Register(builder).AllowAnonymous().Produces<PaginationResult<string>>();";

    [Theory(DisplayName = "Caller metadata covers the route actually created on each helper return path")]
    [InlineData("if (Enabled) return " + FirstMapping + "; return " + SecondMapping + ";", 0)]
    [InlineData("if (Enabled) { var first = " + FirstMapping + "; return first; } return " + SecondMapping + ";", 0)]
    [InlineData("var first = " + FirstMapping + "; if (Enabled) return first; return first;", 0)]
    [InlineData("var first = " + FirstMapping + "; var second = " + SecondMapping
        + "; if (Enabled) return first; return second;", 2)]
    public async Task MetadataFromMultipleHelperReturns(string body, int violations)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => {{RegisterWithMetadata}}

            private static RouteHandlerBuilder Register(EndpointMapBuilder builder)
            {
                {{body}}
            }

            private static bool Enabled => Environment.TickCount > 0;
            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Count(diagnostic => diagnostic.Id == HttpDiagnosticIds.Authorization).ShouldBe(violations);
        diagnostics.Count(diagnostic => diagnostic.Id == HttpDiagnosticIds.Pagination).ShouldBe(violations);
        diagnostics.Length.ShouldBe(violations * 2);
    }

    [Fact(DisplayName = "Selecting an existing route cannot supply metadata to both registrations")]
    public async Task SelectionOfAlreadyMappedRoutes()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                var first = builder.MapGet("/first", Handle);
                var second = builder.MapGet("/second", Handle);
                Select(first, second).AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static RouteHandlerBuilder Select(RouteHandlerBuilder first, RouteHandlerBuilder second)
            {
                if (Environment.TickCount > 0) return first;
                return second;
            }

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order(StringComparer.Ordinal)
            .ShouldBe([HttpDiagnosticIds.Authorization, HttpDiagnosticIds.Authorization, HttpDiagnosticIds.Pagination, HttpDiagnosticIds.Pagination]);
    }
}
