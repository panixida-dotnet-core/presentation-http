using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Authorization follows a delegate passed to and invoked by a mapping helper")]
    [InlineData(true, "", true)]
    [InlineData(true, ".AllowAnonymous()", false)]
    [InlineData(false, "", true)]
    [InlineData(false, ".AllowAnonymous()", false)]
    public async Task PassedMappingDelegate(bool local, string authorization, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        var declaration = "static void Register(Action action) => action();";
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Register(() => builder.MapGet(builder.Route, TypedResults.NoContent){{authorization}});
                {{(local ? declaration : string.Empty)}}
            }

            {{(local ? string.Empty : declaration)}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "Caller metadata applies to routes returned by forwarded delegate parameters")]
    public async Task MetadataOnForwardedDelegateResult()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Register(() => builder.MapGet(builder.Route, Handle))
                    .AllowAnonymous().Produces<PaginationResult<string>>();
            }

            private static RouteHandlerBuilder Register(Func<RouteHandlerBuilder> create) => Invoke(create);
            private static RouteHandlerBuilder Invoke(Func<RouteHandlerBuilder> create) => create();
            private static IResult Handle(PaginationParameters paging) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
