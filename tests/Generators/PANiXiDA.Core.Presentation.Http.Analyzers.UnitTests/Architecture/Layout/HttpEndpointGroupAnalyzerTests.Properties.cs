using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Layout;

public sealed partial class HttpEndpointGroupAnalyzerTests
{
    [Theory(DisplayName = "Group Name agrees with the actual reflected property and interface dispatch")]
    [InlineData("""public string Name => "Widgets";""", "", true)]
    [InlineData("""public string Name => "Other";""", "", false)]
    [InlineData("""public string Name => "Other";""", """public new string Name => "Widgets";""", false)]
    [InlineData("""public string Name => "Widgets";""", """public new string Name => "Other";""", false)]
    [InlineData("""public virtual string Name => "Widgets";""", """public override string Name => "Other";""", false)]
    [InlineData("""public virtual string Name => "Widgets";""", """public new string Name => "Widgets";""", true)]
    [InlineData("""public virtual string Name => "Widgets";""", "", true)]
    [InlineData("""public virtual string Name => "Other";""", """public override string Name => "Widgets";""", true)]
    [InlineData("""string IEndpointGroup.Name => "Widgets";""", "", false)]
    [InlineData("""string IEndpointGroup.Name => "Other";""", ConstantName, false)]
    [InlineData("""string IEndpointGroup.Name => "Widgets";""", ConstantName, true)]
    [InlineData("""public string Name => "Widgets";""", """public new int Name => 0;""", false)]
    [InlineData("""public string Name => "Widgets";""", """public new static string Name => "Widgets";""", false)]
    [InlineData("""public string Name => "Widgets";""", """private new static string Name => "Other";""", true)]
    public async Task InheritedAndHidden(string inherited, string declared, bool valid)
    {
        using var workspace = new HttpWorkspace(projectDirectory: ProjectDirectory);
        workspace.Add(FeatureFolder + GroupFile, $$"""
            namespace {{WidgetsNamespace}};

            internal abstract class GroupBase : IEndpointGroup
            {
                {{inherited}}
                public string Route => "/widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }

            internal sealed class WidgetsEndpoints : GroupBase
            {
                {{declared}}
            }
            """);

        AssertDiagnostics(await HttpWorkspace.AnalyzeAsync(workspace.Project), valid ? [] : [HttpDiagnosticIds.GroupName]);
    }

    [Fact(DisplayName = "An override of a hidden Name does not change the IEndpointGroup slot")]
    public async Task HiddenVirtualSlot()
    {
        using var workspace = new HttpWorkspace(projectDirectory: ProjectDirectory);
        workspace.Add(FeatureFolder + GroupFile, $$"""
            namespace {{WidgetsNamespace}};

            internal abstract class GroupBase : IEndpointGroup
            {
                public virtual string Name => "Other";
                public string Route => "/widgets";
                public ApiVersion ApiVersion => new(1, 0);
                public void Map(IEndpointRouteBuilder endpoints) { }
            }

            internal abstract class GroupAlias : GroupBase
            {
                public new virtual string Name => "Widgets";
            }

            internal sealed class WidgetsEndpoints : GroupAlias
            {
                public override string Name => "Widgets";
            }
            """);

        AssertDiagnostics(await HttpWorkspace.AnalyzeAsync(workspace.Project), HttpDiagnosticIds.GroupName);
    }

    [Fact(DisplayName = "A group without a Name implementation cannot establish its feature metadata")]
    public async Task MissingName()
    {
        using var workspace = new HttpWorkspace(projectDirectory: ProjectDirectory);
        workspace.Add(FeatureFolder + GroupFile, GroupSource(WidgetsNamespace, GroupType, string.Empty));

        AssertDiagnostics(await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0535"), HttpDiagnosticIds.GroupName);
    }

    [Theory(DisplayName = "A group auto-initializer is constant only when the backing value cannot be reassigned")]
    [InlineData("""public string Name { get; } = nameof(Widgets);""", "public WidgetsEndpoints() { }", true)]
    [InlineData("""public string Name { get; } = nameof(Widgets);""", "public WidgetsEndpoints() => _ = this.Name;", true)]
    [InlineData("""public string Name { get; } = nameof(Widgets);""", """public WidgetsEndpoints() => Name = "Other";""", false)]
    [InlineData("""public string Name { get; } = nameof(Widgets);""", """public WidgetsEndpoints() : this(0) { } private WidgetsEndpoints(int _) { this.Name = "Other"; }""", false)]
    [InlineData("""public string Name { get; set; } = nameof(Widgets);""", "", false)]
    [InlineData("""public string Name { get; }""", "", false)]
    [InlineData("""public string Name => null!;""", "", false)]
    [InlineData("""public string Name => "";""", "", false)]
    public async Task ActualNameValue(string name, string constructor, bool valid)
    {
        using var workspace = new HttpWorkspace(projectDirectory: ProjectDirectory);
        workspace.Add(FeatureFolder + GroupFile, GroupSource(WidgetsNamespace, GroupType, name + "\n" + constructor));

        AssertDiagnostics(await HttpWorkspace.AnalyzeAsync(workspace.Project), valid ? [] : [HttpDiagnosticIds.GroupName]);
    }

    [Fact(DisplayName = "An unresolved constructor member is not a write to the group Name")]
    public async Task UnresolvedConstructorMember()
    {
        using var workspace = new HttpWorkspace(projectDirectory: ProjectDirectory);
        workspace.Add(FeatureFolder + GroupFile, GroupSource(WidgetsNamespace, GroupType, """
            public string Name { get; } = nameof(Widgets);
            public WidgetsEndpoints() => MissingReceiver.Name = "Other";
            """));

        AssertDiagnostics(await HttpWorkspace.AnalyzeAsync(workspace.Project, "CS0103"));
    }

    [Theory(DisplayName = "Generated partial Name is evaluated once and cannot hide an authored file outside its feature")]
    [InlineData(FeatureFolder, ConstantName, true, false)]
    [InlineData(FeatureFolder, WrongName, false, false, HttpDiagnosticIds.GroupName)]
    [InlineData("Other/" + FeatureFolder, WrongName, true, false, HttpDiagnosticIds.GroupLayout, HttpDiagnosticIds.GroupName)]
    [InlineData("Other/" + FeatureFolder, ConstantName, false, true, HttpDiagnosticIds.GroupLayout)]
    public async Task PartialGroup(string folder, string implementation, bool useGenerator, bool generatedContract, params string[] expected)
    {
        using var workspace = new HttpWorkspace(projectDirectory: ProjectDirectory);
        var name = implementation.Replace("public string", "public partial string", StringComparison.Ordinal);
        var parts = GroupSource(WidgetsNamespace, GroupType, "public partial string Name { get; }");
        var body = $$"""
            namespace {{WidgetsNamespace}};
            internal sealed partial class WidgetsEndpoints { {{name}} }
            """;

        workspace.Add(folder + GroupFile, generatedContract ? body : parts);
        var generated = generatedContract ? parts : body;
        if (useGenerator)
        {
            AssertDiagnostics(await AnalyzeWithGeneratorAsync(workspace, generated), expected);
            return;
        }

        workspace.Add("Generated/PartialGroup.g.cs", generated);
        AssertDiagnostics(await HttpWorkspace.AnalyzeAsync(workspace.Project), expected);
    }
}
