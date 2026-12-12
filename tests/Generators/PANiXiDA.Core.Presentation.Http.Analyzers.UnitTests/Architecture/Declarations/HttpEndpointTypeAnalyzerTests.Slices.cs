using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    private const string SliceNamespace = "Sample.Presentation.Features.Widgets.Read.List";
    private const string SliceFolder = "Features/Widgets/Read/List/";
    private const string ForeignNamespace = "Sample.Presentation.Features.Other.Read.List";

    [Theory(DisplayName = "Endpoint placement follows its actual generic group for authored and generated declarations")]
    [InlineData(SliceFolder + "ListEndpoint.cs", false, SliceNamespace, true)]
    [InlineData(SliceFolder + "ListEndpoint.cs", false, ForeignNamespace, false)]
    [InlineData("Other/" + SliceFolder + "ListEndpoint.cs", false, SliceNamespace, false)]
    [InlineData("Generated/ListEndpoint.g.cs", false, SliceNamespace, true)]
    [InlineData("Generated/ListEndpoint.g.cs", false, ForeignNamespace, false)]
    [InlineData("ListEndpoint.cs", true, SliceNamespace, true)]
    [InlineData("ListEndpoint.cs", true, ForeignNamespace, false)]
    public async Task SliceLayout(string file, bool generator, string endpointNamespace, bool valid)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        workspace.AddGroup();
        var compilation = await CompileAsync(workspace, generator, (file, SliceEndpoint(endpointNamespace, string.Empty)));

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(valid ? [] : [HttpDiagnosticIds.EndpointLayout]);
    }

    [Theory(DisplayName = "Endpoint contract and mapper references are checked in authored and generated slices")]
    [InlineData(SliceFolder, SourceExtension, false, true)]
    [InlineData(SliceFolder, SourceExtension, false, false)]
    [InlineData("Generated/", GeneratedExtension, false, true)]
    [InlineData("Generated/", GeneratedExtension, false, false)]
    [InlineData("", SourceExtension, true, true)]
    [InlineData("", SourceExtension, true, false)]
    public async Task SliceContracts(string folder, string extension, bool generator, bool valid)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        workspace.AddGroup();
        var request = valid ? "BodyRequest" : "Body";
        var response = valid ? "ItemResponse" : "Item";
        var mapperNamespace = valid ? SliceNamespace : ForeignNamespace;
        var compilation = await CompileAsync(workspace, generator,
            (folder + "ListEndpoint" + extension, SliceEndpoint(SliceNamespace, $$"""
                private static void Describe(Microsoft.AspNetCore.Builder.RouteHandlerBuilder route)
                {
                    route.Accepts<{{request}}[]>("application/json");
                    route.Produces<PaginationResult<{{response}}>>();
                    _ = typeof({{mapperNamespace}}.ListMapper);
                }
                """)),
            (folder + "Contracts" + extension, $$"""
                namespace {{SliceNamespace}};
                internal sealed record {{request}};
                internal sealed record {{response}};
                """),
            (folder + "ListMapper" + extension, $$"""
                namespace {{mapperNamespace}};
                internal static class ListMapper;
                """));

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(valid ? [] :
            [HttpDiagnosticIds.RequestSuffix, HttpDiagnosticIds.ResponseSuffix, HttpDiagnosticIds.Colocation]);
    }

    [Theory(DisplayName = "Only actual contracts and mapper symbols from every partial endpoint declaration are checked")]
    [InlineData(SourceExtension, false)]
    [InlineData(GeneratedExtension, false)]
    [InlineData(SourceExtension, true)]
    public async Task SlicePartsAcrossDeclarations(string extension, bool generator)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        workspace.AddGroup();
        workspace.Add(SliceFolder + "ListEndpoint.cs", SliceEndpoint(SliceNamespace, string.Empty));
        workspace.Add(SliceFolder + "Contracts.cs", $$"""
            namespace {{SliceNamespace}};
            internal sealed record Input;
            internal sealed record RegisteredService;
            """);
        workspace.Add("Other/SplitRequest.cs", $$"""
            namespace {{SliceNamespace}};
            internal sealed partial record SplitRequest;
            """);
        workspace.Add(SliceFolder + "SplitRequest.cs", $$"""
            namespace {{SliceNamespace}};
            internal sealed partial record SplitRequest;
            """);
        workspace.Add("Other/RemoteMapper.cs", $$"""
            namespace {{SliceNamespace}};
            internal static class RemoteMapper
            {
                internal static void Run() { }
            }
            """);
        var compilation = await CompileAsync(workspace, generator, (SliceFolder + "Part" + extension, $$"""
            namespace {{SliceNamespace}};

            internal sealed partial class ListEndpoint
            {
                private static void Helper(Input input, SplitRequest request,
                    [Microsoft.AspNetCore.Mvc.FromServices] RegisteredService service,
                    {{ForeignNamespace}}.ForeignModel foreign)
                {
                    Action callback = RemoteMapper.Run;
                    int ImaginaryMapper = 0;
                    _ = ImaginaryMapper;
                    new FakeMetadata().Produces<RegisteredService>();
                    new FakeMetadata().Accepts<RegisteredService>();
                }

                private sealed class IndependentRegistration
                {
                    internal static void Describe(RouteHandlerBuilder route) => route.Produces<RegisteredService>();
                }
            }
            """), (SliceFolder + "Support" + extension, $$"""
            namespace {{ForeignNamespace}} { internal sealed record ForeignModel; }
            namespace {{SliceNamespace}}
            {
                internal sealed class FakeMetadata
                {
                    internal void Produces<T>() { }
                    internal void Accepts<T>() { }
                }
            }
            """));

        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => (diagnostic.Id, Name: Identifier(diagnostic))).Order().ShouldBe(
        [
            (HttpDiagnosticIds.RequestSuffix, "Input"),
            (HttpDiagnosticIds.Colocation, "RemoteMapper"),
            (HttpDiagnosticIds.Colocation, "SplitRequest")
        ]);
        diagnostics.Single(diagnostic => Identifier(diagnostic) == "SplitRequest").Location.SourceTree!.FilePath.ShouldEndWith("Other/SplitRequest.cs");
    }

    [Theory(DisplayName = "A source file marked as generated uses logical contract placement")]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("invalid", false)]
    public async Task ConfiguredGeneratedContract(string setting, bool valid)
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        workspace.AddGroup();
        workspace.Add(SliceFolder + "ListEndpoint.cs", SliceEndpoint(SliceNamespace, "private static void Read(ItemRequest item) { }"));
        workspace.Add("Other/ItemRequest.cs", $$"""
            namespace {{SliceNamespace}};
            internal sealed record ItemRequest;
            """);
        var project = workspace.Project;
        var config = SourceText.From($"root = true\n[Other/*.cs]\ngenerated_code = {setting}");
        var configured = project.Solution.AddAnalyzerConfigDocument(DocumentId.CreateNewId(project.Id), ".editorconfig", config,
            filePath: "/project/.editorconfig").GetProject(project.Id)!;

        var diagnostics = await HttpWorkspace.AnalyzeAsync(configured);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(valid ? [] : [HttpDiagnosticIds.Colocation]);
    }

    [Fact(DisplayName = "An authored contract shares the namespace of a generated endpoint without inheriting its virtual folder")]
    public async Task AuthoredContractForGeneratedEndpoint()
    {
        using var workspace = new HttpWorkspace(projectDirectory: "/project");
        workspace.AddGroup();
        workspace.Add(SliceFolder + "ItemRequest.cs", $$"""
            namespace {{SliceNamespace}};
            internal sealed record ItemRequest;
            """);
        var compilation = await CompileAsync(workspace, true,
            ("ArbitraryEndpoint.cs", SliceEndpoint(SliceNamespace, "private static void Read(ItemRequest item) { }")));

        (await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions)).ShouldBeEmpty();
    }

    private static string SliceEndpoint(string endpointNamespace, string members) => $$"""
        using Sample.Presentation.Features.Widgets;
        namespace {{endpointNamespace}};

        internal sealed partial class ListEndpoint : IEndpoint<WidgetsEndpoints>
        {
            public string Name => "ListWidgets";
            public string Route => "/";
            public string Summary => "List widgets";
            public void Map(EndpointMapBuilder builder) { }
            {{members}}
        }
        """;
}
