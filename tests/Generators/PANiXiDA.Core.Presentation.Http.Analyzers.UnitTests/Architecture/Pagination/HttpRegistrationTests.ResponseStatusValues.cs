using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Only the possible assigned status values determine whether an empty result may be HTTP 200")]
    [InlineData("Apply(context, flag);", "choice ? 404 : 400", false)]
    [InlineData("Apply(context, flag);", "choice ? 404 : 200", true)]
    [InlineData("Apply(context, flag);", "choice ? 200 : 404", true)]
    [InlineData("Apply(context, true);", "choice ? 404 : 200", false)]
    [InlineData("Apply(context, false);", "choice ? 404 : 200", true)]
    [InlineData("Apply(context, true);", "!choice ? 200 : 404", false)]
    [InlineData("Apply(context, false);", "!choice ? 200 : 404", true)]
    [InlineData("Apply(context, flag);", "(choice && false) ? 200 : 404", false)]
    [InlineData("Apply(context, flag);", "choice switch { true => 404, _ => 400 }", false)]
    [InlineData("Apply(context, flag);", "choice switch { true => 404, false => 400 }", false)]
    [InlineData("Apply(context, flag);", "choice switch { not false => 404, _ => 400 }", false)]
    [InlineData("Apply(context, flag);", "choice switch { true => 404, _ => 200 }", true)]
    [InlineData("Apply(context, true);", "choice switch { true => 404, _ => 200 }", false)]
    [InlineData("Apply(context, false);", "choice switch { true => 404, _ => 200 }", true)]
    [InlineData("Apply(context, true);", "choice switch { true when Environment.TickCount > 0 => 404, _ => 200 }", true)]
    [InlineData("Apply(context, false);", "choice switch { false when choice => 200, _ => 404 }", false)]
    [InlineData("Apply(context, flag);", "(short)1 switch { 1 => 200, _ => 404 }", true)]
    [InlineData("Apply(context, flag);", "((string?)null) switch { null => 404, _ => 200 }", false)]
    [InlineData("Apply(context, flag);", "choice ? 404 : throw new InvalidOperationException()", false)]
    [InlineData("context.Response.StatusCode = 404; if (Environment.TickCount > 0) Apply(context, flag);", "choice ? 404 : 400", false)]
    [InlineData("context.Response.StatusCode = 404; if (Environment.TickCount > 0) Apply(context, flag);", "choice ? 404 : 200", true)]
    [InlineData("WriteCode(context, (short)404);", "200", false)]
    [InlineData("WriteCode(context, (short)200);", "404", true)]
    [InlineData("WriteCode(context, (short)Environment.TickCount);", "404", true)]
    public async Task PaginationFromAssignedStatusAlternatives(string call, string value, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<string>>();

            private static IResult Handle(PaginationParameters parameters, SortingParameters sorting, HttpContext context, bool usePage, bool flag)
            {
                if (usePage) return TypedResults.Ok((PaginationResult<string>)null!);
                {{call}}
                return Results.Empty;
            }

            private static void Apply(HttpContext context, bool choice) => context.Response.StatusCode = {{value}};

            private static void WriteCode(HttpContext context, short code) => context.Response.StatusCode = code;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }
}
