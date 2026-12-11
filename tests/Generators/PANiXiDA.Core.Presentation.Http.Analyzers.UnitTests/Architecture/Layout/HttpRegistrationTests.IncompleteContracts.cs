using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Fact(DisplayName = "Incomplete endpoint group metadata reports missing getters at the group declaration")]
    public async Task MissingGroupProperties()
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Features/Widgets/WidgetsEndpoints.cs", """
            namespace Sample.Presentation.Features.Widgets;
            internal sealed class WidgetsEndpoints : IEndpointGroup
            {
                public string Name => "Widgets";
                public void Map(IEndpointRouteBuilder endpoints) { }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0535", "CS0535");

        diagnostics.Count(diagnostic => diagnostic.Id == "PHTTP004").ShouldBe(2);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Location.SourceTree != null);
    }

    [Fact(DisplayName = "A group with a setter-only implementation still needs a public getter")]
    public async Task MissingGroupGetter()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(metadata: "public string Name { set { } }");

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0535");

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PHTTP003", "PHTTP004", "PHTTP014"]);
    }

    [Fact(DisplayName = "A source folder in another namespace identifies an actionable co-location target")]
    public async Task ContractsInSameFolderAndDifferentNamespace()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static NoContent Handle(Foreign.ListRequest request) => TypedResults.NoContent();
            """);
        workspace.Add("Features/Widgets/Read/List/ListRequest.cs", """
            namespace Foreign;
            internal sealed record ListRequest(string Term);
            """);

        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PHTTP011");
        diagnostic.Properties["Target"].ShouldBe("Sample.Presentation.Features.Widgets.Read.List");
    }

    [Theory(DisplayName = "Route metadata can refer to a runtime type or a declared interface")]
    [InlineData("typeof(Contract)", "internal interface Contract;")]
    [InlineData("ResponseType", "internal enum Contract { Value }")]
    public async Task NonConcreteResponseMetadata(string responseType, string contract)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            private static Type ResponseType => typeof(Contract);
            public void Map(EndpointMapBuilder builder) =>
                builder.MapGet(builder.Route, Handler).Produces(200, {{responseType}});
            private static NoContent Handler() => TypedResults.NoContent();
            """);
        workspace.Add("Features/Widgets/Read/List/Contract.cs", $$"""
            namespace Sample.Presentation.Features.Widgets.Read.List;
            {{contract}}
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }
}
