using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Pagination follows results through configured framework awaitables")]
    [InlineData("Task")]
    [InlineData("ValueTask")]
    public async Task PaginationThroughConfiguredAwaitable(string task)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static async Task<IResult> Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting)
            {
                var configured = {{task}}.FromResult(TypedResults.Ok(Page())).ConfigureAwait(false);
                return await configured;
            }
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Pagination follows generic helper results and terminates recursive traversal")]
    public async Task PaginationThroughResultHelpers()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static Task<IResult> Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => Read(Page());
            private static Task<IResult> Read<T>(T page) => Task.FromResult<IResult>(Create(page));
            private static IResult Create<T>(T page) => Environment.TickCount > 0 ? TypedResults.Ok(page) : Forward(page);
            private static IResult Forward<T>(T page) => Create(page);
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Pagination reads payload types through framework awaitables")]
    [InlineData("Task<Ok<PaginationResult<ItemResponse>>>", "Task.Run(() => TypedResults.Ok(Page()))")]
    [InlineData("ValueTask<Ok<PaginationResult<ItemResponse>>>", "Cached")]
    [InlineData("ValueTask<Ok<PaginationResult<ItemResponse>>>", "new(Task.FromResult(TypedResults.Ok(Page())))")]
    public async Task PaginationThroughTypedAwaitables(string resultType, string result)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static {{resultType}} Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => {{result}};
            private static ValueTask<Ok<PaginationResult<ItemResponse>>> Cached => ValueTask.FromResult(TypedResults.Ok(Page()));
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "Pagination follows a local function that returns the registered response")]
    [InlineData("PaginationResult<ItemResponse>", false)]
    [InlineData("string", true)]
    public async Task PaginationThroughMappedLocalFunction(string resultType, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
                static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                    TypedResults.Ok(Read<{{resultType}}>());
            }

            private static T Read<T>() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "Pagination resolves typed result unions returned through properties")]
    [InlineData("NotFound", "TypedResults.NotFound()", false)]
    [InlineData("Ok<string>", "TypedResults.Ok(\"other\")", true)]
    public async Task PaginationThroughTypedUnion(string alternative, string result, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static Results<Ok<PaginationResult<ItemResponse>>, {{alternative}}> Cached =>
                Environment.TickCount > 0 ? TypedResults.Ok(Page()) : {{result}};
            private static Results<Ok<PaginationResult<ItemResponse>>, {{alternative}}> Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => Cached;
            private static PaginationResult<ItemResponse> Page() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PHTTP017"] : []);
    }

    [Fact(DisplayName = "Typed unions and the HTTP success callback expose the paginated response")]
    public async Task SuccessCallbackAndTypedUnion()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
                builder.MapPost(builder.Route, HandleUnion).Produces<PaginationResult<ItemResponse>>();
                builder.MapPatch(builder.Route, HandleMethodGroup).Produces<PaginationResult<ItemResponse>>();
                builder.MapPut(builder.Route, HandleValueTask).Produces<PaginationResult<ItemResponse>>();
                builder.MapDelete(builder.Route, HandleValueTaskConstructor).Produces<PaginationResult<ItemResponse>>();
            }

            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                ReadPage().ToHttpResult(onSuccess: page => TypedResults.Ok(page));

            private static IResult HandleMethodGroup([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                ReadPage().ToHttpResult(onSuccess: TypedResults.Ok);

            private static Results<Ok<PaginationResult<ItemResponse>>, NotFound> HandleUnion([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                TypedResults.Ok(ReadPage().Value);

            private static ValueTask<Ok<PaginationResult<ItemResponse>>> HandleValueTask([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                ValueTask.FromResult(TypedResults.Ok(ReadPage().Value));

            private static ValueTask<Ok<PaginationResult<ItemResponse>>> HandleValueTaskConstructor([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) =>
                new(TypedResults.Ok(ReadPage().Value));

            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/ItemResponse.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
