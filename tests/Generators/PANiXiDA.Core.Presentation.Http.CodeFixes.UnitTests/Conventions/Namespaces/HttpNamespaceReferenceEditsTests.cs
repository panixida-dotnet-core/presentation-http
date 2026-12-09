using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Conventions.Namespaces;

public sealed class HttpNamespaceReferenceEditsTests
{
    private const string TargetNamespace = "Sample.Current";
    private const string PreviousNamespace = "Sample.Obsolete";

    [Fact(DisplayName = "Namespace cleanup declines to remove an obsolete using with a comment inside the directive")]
    public async Task CleanupPreservesCommentedImports()
    {
        using var workspace = new HttpWorkspace();
        var document = workspace.Add("Uses.cs", $$"""
            using /* retain */ {{PreviousNamespace}};
            internal static class Uses;
            """);

        var result = await HttpEdits.RemoveObsoleteUsingsAsync(document.Project.Solution, [document.Id], PreviousNamespace, HttpWorkspace.Token);

        result.ShouldBeNull();
    }

    [Theory(DisplayName = "Namespace repair rebinds qualified names and static member access to the moved type")]
    [InlineData("static Sample.Obsolete.Moved? Field => null;", "static global::Sample.Current.Moved? Field => null;")]
    [InlineData("static int Read() => Sample.Obsolete.Moved.Value;", "static int Read() => global::Sample.Current.Moved.Value;")]
    [InlineData("static Moved? Field => null;", "static global::Sample.Current.Moved? Field => null;")]
    [InlineData("static Moved.Nested? Field => null;", "static global::Sample.Current.Moved.Nested? Field => null;")]
    [InlineData("static int Read() => Moved.Value;", "static int Read() => global::Sample.Current.Moved.Value;")]
    [InlineData("static Sample.Current.Moved? Field => null;", "static Sample.Current.Moved? Field => null;")]
    public async Task RebindReference(string reference, string expected)
    {
        using var workspace = new HttpWorkspace();
        workspace.Add("Moved.cs", """
            namespace Sample.Current;
            internal sealed class Moved { internal static int Value => 1; internal sealed class Nested; }
            """);
        workspace.Add("Obsolete.cs", """
            namespace Sample.Obsolete;
            internal sealed class Moved { internal static int Value => 2; }
            """);
        var use = workspace.Add("Use.cs", $$"""
            using Sample.Obsolete;
            internal static class Use { {{reference}} }
            """);
        var root = (await use.GetSyntaxRootAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var name = root.DescendantNodes().OfType<SimpleNameSyntax>().Where(node => node.Identifier.ValueText == "Moved").ShouldHaveSingleItem();
        var annotation = new SyntaxAnnotation();
        var tracked = use.WithSyntaxRoot(root.ReplaceNode(name, name.WithAdditionalAnnotations(annotation)));
        var compilation = (await tracked.Project.GetCompilationAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        var target = compilation.GetTypeByMetadataName(TargetNamespace + ".Moved").ShouldNotBeNull();

        var solution = await HttpEdits.RepairNamespaceReferencesAsync(tracked.Project.Solution,
            new Dictionary<DocumentId, SyntaxAnnotation> { [tracked.Id] = annotation }, target, TargetNamespace, HttpWorkspace.Token);

        var updated = solution.GetDocument(use.Id).ShouldNotBeNull();
        (await updated.GetTextAsync(HttpWorkspace.Token)).ToString().ShouldContain(expected);
        var finalCompilation = (await updated.Project.GetCompilationAsync(HttpWorkspace.Token)).ShouldNotBeNull();
        finalCompilation.GetDiagnostics(HttpWorkspace.Token).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ShouldBeEmpty();
    }
}
