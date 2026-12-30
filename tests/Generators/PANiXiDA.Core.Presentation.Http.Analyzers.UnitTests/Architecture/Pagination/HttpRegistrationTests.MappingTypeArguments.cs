using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Pagination binds generic Produces types through each registration helper")]
    [InlineData("string", false)]
    [InlineData("int", true)]
    public async Task PaginationWithGenericMetadata(string argument, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register<{{argument}}>(builder, Handle);

            private static void Register<T>(EndpointMapBuilder builder, Func<PaginationParameters, SortingParameters, IResult> handler) =>
                MapPage<T>(builder, handler);

            private static void MapPage<T>(EndpointMapBuilder builder, Func<PaginationParameters, SortingParameters, IResult> handler) =>
                builder.MapGet(builder.Route, handler).Produces<PaginationResult<T>>();

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "An inline handler inherits the generic route helper's bound type arguments")]
    [InlineData("string", false)]
    [InlineData("int", true)]
    public async Task PaginationWithGenericHandler(string argument, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register<{{argument}}>(builder);

            private static void Register<T>(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, (PaginationParameters paging, SortingParameters sorting) =>
                    TypedResults.Ok((PaginationResult<T>)null!)).Produces<PaginationResult<string>>();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Theory(DisplayName = "Non-generic Produces metadata uses the status and type passed to a mapping helper")]
    [InlineData(200, "string", false)]
    [InlineData(201, "string", true)]
    [InlineData(200, "int", true)]
    public async Task PaginationWithForwardedMetadata(int status, string pageArgument, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) =>
                Register(builder, typeof(PaginationResult<{{pageArgument}}>), {{status}});

            private static void Register(EndpointMapBuilder builder, Type responseType, int status) =>
                builder.MapGet(builder.Route, Handle).Produces(statusCode: status, responseType: responseType);

            private static IResult Handle(PaginationParameters paging, SortingParameters sorting) => TypedResults.Ok((PaginationResult<string>)null!);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }
}
