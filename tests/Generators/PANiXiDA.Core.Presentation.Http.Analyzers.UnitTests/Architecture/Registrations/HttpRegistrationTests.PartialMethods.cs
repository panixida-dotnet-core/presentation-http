using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Partial endpoint and group registrations are read from their implementing declarations")]
    [InlineData("", true)]
    [InlineData(".RequireAuthorization()", false)]
    public async Task PartialMappings(string groupConvention, bool missingAuthorization)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/WidgetsEndpoints.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal sealed partial class WidgetsEndpoints : IEndpointGroup
            {
                public string Route => "/widgets";
                public string Name => "Widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public partial void Map(IEndpointRouteBuilder endpoints);
            }
            """);
        workspace.Add("Features/Widgets/WidgetsEndpoints.Mapping.cs", $$"""
            namespace Sample.Presentation.Features.Widgets;
            internal sealed partial class WidgetsEndpoints
            {
                public partial void Map(IEndpointRouteBuilder endpoints) =>
                    EndpointMapper.MapGroupEndpoints<WidgetsEndpoints>(endpoints){{groupConvention}};
            }
            """);
        workspace.AddEndpoint("ListEndpoint", "public partial void Map(EndpointMapBuilder builder);", modifiers: "internal sealed partial");
        workspace.Add("Features/Widgets/Read/List/ListEndpoint.Mapping.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed partial class ListEndpoint
            {
                public partial void Map(EndpointMapBuilder builder) =>
                    builder.MapGet(builder.Route, TypedResults.NoContent).Produces<PaginationResult<ItemResponse>>();
            }
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(missingAuthorization ? ["PHTTP015", "PHTTP017"] : ["PHTTP017"]);
    }

    [Fact(DisplayName = "A generic partial handler helper binds its payload from the implementing declaration")]
    public async Task PartialResultHelper()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static partial IResult Handle([AsParameters] PaginationParameters page, [AsParameters] SortingParameters sorting);
            private static partial IResult Wrap<T>(T page);
            """, modifiers: "internal sealed partial");
        workspace.Add("Features/Widgets/Read/List/ListEndpoint.Handlers.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed partial class ListEndpoint
            {
                private static partial IResult Handle(PaginationParameters page, SortingParameters sorting) => Wrap(ReadPage());
                private static partial IResult Wrap<T>(T page) => TypedResults.Ok(page);
                private static PaginationResult<ItemResponse> ReadPage() => throw new NotImplementedException();
            }
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldBeEmpty();
    }
}
