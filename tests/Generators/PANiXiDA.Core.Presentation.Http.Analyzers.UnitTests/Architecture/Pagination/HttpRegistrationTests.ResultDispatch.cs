using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Only a known mapped handler implementation can establish a paginated response")]
    [InlineData("virtual", "internal sealed class AlternateFactory : PageFactory { public override IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(\"wrong\"); }", "AlternateFactory", true)]
    [InlineData("", "", "PageFactory", false)]
    public async Task PaginationHandlerDispatch(string modifier, string overrideType, string implementation, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            private readonly PageFactory factory = new {{implementation}}();
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, factory.Handle).Produces<PaginationResult<ItemResponse>>();
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal class PageFactory
            {
                public {{modifier}} IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => TypedResults.Ok(ReadPage());
                private static PaginationResult<ItemResponse> ReadPage() => throw new NotImplementedException();
            }
            {{overrideType}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "Only a known success callback implementation can establish a paginated response")]
    [InlineData("virtual", "internal sealed class AlternateFactory : PageFactory { public override IResult Create(PaginationResult<ItemResponse> page) => TypedResults.Ok(\"wrong\"); }", true)]
    [InlineData("", "", false)]
    public async Task PaginationSuccessCallbackDispatch(string modifier, string overrideType, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle).Produces<PaginationResult<ItemResponse>>();
            private static IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting, [Microsoft.AspNetCore.Mvc.FromServices] PageFactory factory) =>
                ReadPage().ToHttpResult(onSuccess: factory.Create);
            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal class PageFactory
            {
                public {{modifier}} IResult Create(PaginationResult<ItemResponse> page) => TypedResults.Ok(page);
            }
            {{overrideType}}
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }

    [Theory(DisplayName = "A typed result contract proves the payload of a virtual handler or callback")]
    [InlineData("factory.Handle", "PaginationResult<ItemResponse>", false)]
    [InlineData("Handle", "PaginationResult<ItemResponse>", false)]
    [InlineData("factory.Handle", "string", true)]
    [InlineData("Handle", "string", true)]
    public async Task PaginationUsesDeclaredResultForVirtualDispatch(string handler, string payload, bool hasDiagnostic)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            private readonly PageFactory factory = new();
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, {{handler}}).Produces<PaginationResult<ItemResponse>>();
            private IResult Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => ReadPage().ToHttpResult(onSuccess: factory.Create);
            private static Result<PaginationResult<ItemResponse>> ReadPage() => throw new NotImplementedException();
            """);
        workspace.Add("Features/Widgets/Read/List/Contracts.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed record ItemResponse(string Name);
            internal class PageFactory
            {
                public virtual Ok<{{payload}}> Handle([AsParameters] PaginationParameters parameters, [AsParameters] SortingParameters sorting) => throw new NotImplementedException();
                public virtual Ok<{{payload}}> Create(PaginationResult<ItemResponse> page) => throw new NotImplementedException();
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasDiagnostic ? ["PHTTP017"] : []);
    }
}
