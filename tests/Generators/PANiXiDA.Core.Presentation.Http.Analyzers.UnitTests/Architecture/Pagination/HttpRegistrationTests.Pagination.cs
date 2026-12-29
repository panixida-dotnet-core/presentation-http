using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Fact(DisplayName = "An inherited page property counts toward the single public page property")]
    public async Task InheritedPageProperty()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Valid).Produces<InheritedResponse>();
                builder.MapPost(builder.Route, Invalid).Produces<TwoPagesResponse>();
                builder.MapPatch(builder.Route, Hidden).Produces<HidesPageResponse>();
            }
            private static IResult Valid([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) => TypedResults.Ok(new InheritedResponse());
            private static IResult Invalid([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) => TypedResults.Ok(new TwoPagesResponse());
            private static IResult Hidden([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) => TypedResults.Ok(new HidesPageResponse());
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal record BaseResponse
            {
                public PaginationResult<string> Page { get; } = null!;
            }
            internal sealed record InheritedResponse : BaseResponse;
            internal sealed record TwoPagesResponse : BaseResponse
            {
                public PaginationResult<string> AnotherPage { get; } = null!;
            }
            internal sealed record HidesPageResponse : BaseResponse
            {
                public new PaginationResult<string> Page { get; } = null!;
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP017");
        diagnostic.GetMessage().ShouldContain("Invalid");
    }

    [Fact(DisplayName = "Pagination follows the mapped handler and matches returned 200 response types")]
    public async Task PaginationChecksEachRegistration()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Valid).Produces<WrappedResponse>();
                builder.MapPost(builder.Route, Valid).Produces<PaginationResult<ItemResponse>>();
                builder.MapPatch(builder.Route, UnrelatedOk).Produces<WrappedResponse>();
                builder.MapPut(builder.Route, InvalidWrapper).Produces<InvalidResponse>();
                builder.MapDelete(builder.Route, () => TypedResults.Ok(Page())).Produces<WrappedResponse>();
            }

            private static IResult Valid(PaginationParameters parameters, SortingParameters sorting) =>
                TypedResults.Ok(new WrappedResponse(Page(), 7));

            private static IResult UnrelatedOk(PaginationParameters parameters, SortingParameters sorting)
            {
                _ = TypedResults.Ok(new WrappedResponse(Page(), 7));
                return TypedResults.Ok(0);
            }

            private static IResult InvalidWrapper(PaginationParameters parameters, SortingParameters sorting) =>
                TypedResults.Ok(new InvalidResponse(Page(), Page()));

            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal sealed record WrappedResponse(PaginationResult<ItemResponse> Page, int Count);
            internal sealed record InvalidResponse(PaginationResult<ItemResponse> First, PaginationResult<ItemResponse> Second);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Length.ShouldBe(4);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PHTTP017");
    }

    [Theory(DisplayName = "Pagination resolves unchanged callback aliases and checks reassigned ones conservatively")]
    [InlineData("", false)]
    [InlineData("map = _ => TypedResults.Ok(0);", true)]
    public async Task LocalSuccessCallback(string reassignment, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();

            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting)
            {
                Func<PaginationResult<ItemResponse>, IResult> map = page => TypedResults.Ok(page);
                {{reassignment}}
                var success = map;
                return ReadPage().ToHttpResult(onSuccess: success);
            }

            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        if (hasDiagnostic)
        {
            diagnostics.ShouldHaveSingleItem().Id.ShouldBe("PHTTP017");
        }
        else
        {
            diagnostics.ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Generic success callbacks use the payload types bound at the call site")]
    public async Task ConstructedGenericSuccessCallback()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
                builder.MapPost(builder.Route, Wrap).Produces<WrappedResponse<ItemResponse>>();
            }

            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                ReadPage().ToHttpResult(onSuccess: PassThrough);

            private static IResult Wrap([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                ReadPage().ToHttpResult(onSuccess: PageMapper<ItemResponse>.Wrap);

            private static IResult PassThrough<T>(T value) => TypedResults.Ok(value);

            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal sealed record WrappedResponse<T>(PaginationResult<T> Page);
            internal static class PageMapper<T>
            {
                internal static IResult Wrap(PaginationResult<T> page) => TypedResults.Ok(new WrappedResponse<T>(page));
            }
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP010");
        diagnostic.GetMessage().ShouldContain("WrappedResponse`1");
    }
}
