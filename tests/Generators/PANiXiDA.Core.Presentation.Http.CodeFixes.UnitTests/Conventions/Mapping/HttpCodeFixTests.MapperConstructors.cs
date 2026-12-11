using PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests;

public sealed partial class HttpCodeFixTests
{
    [Theory(DisplayName = "Constructor replacement preserves omitted defaults, parameter direction and partial mapper implementations")]
    [InlineData("new ListQuery()", "record ListQuery(string Name = \"default\") : IQuery<Result>;", "", "ToQuery(string name) => new ListQuery(name);", false)]
    [InlineData("new ListQuery(name)", "class ListQuery : IQuery<Result> { public ListQuery(in string name) { } }", "", "ToQuery(string name) => new ListQuery(name);", false)]
    [InlineData("new ListQuery(name, __arglist(1))", "class ListQuery : IQuery<Result> { public ListQuery(string name, __arglist) { } }", "", "ToQuery(string name) => new ListQuery(name, __arglist(2));", false)]
    [InlineData("new ListQuery()", "record ListQuery : IQuery<Result>;", "", "ToQuery(string name) => new ListQuery();", false)]
    [InlineData("new ListQuery(name)", "record ListQuery(dynamic Name) : IQuery<Result>;", "", "ToQuery(object name) => new ListQuery(name);", false)]
    [InlineData("new ListQuery(name)", "record ListQuery(string Name) : IQuery<Result>;", "", "ToQuery(in string name) => new ListQuery(name);", false)]
    [InlineData("new ListQuery(name)", "record ListQuery(string Name) : IQuery<Result>;", "using System.Runtime.InteropServices;", "ToQuery(string name);", false)]
    [InlineData("new ListQuery(name)", "record ListQuery(string Name) : IQuery<Result>;", "", "ToQuery(string name); internal static partial ListQuery ToQuery(string name) => new ListQuery(name);", true)]
    public async Task EquivalentConstructorSignatures(string construction, string query, string imports, string mapper, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(EndpointClass, $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static Task<Result> Handle(IMediator bus, string name, CancellationToken token) =>
                bus.QueryAsync({{construction}}, token);
            """);
        var modifier = imports.Length != 0 ? "extern" : mapper.Contains("partial", StringComparison.Ordinal) ? "partial" : string.Empty;
        var attribute = imports.Length == 0 ? string.Empty : "[DllImport(\"test\")]";
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", $$"""
            {{imports}}
            namespace Sample.Presentation.Features.Widgets.Read.List;
            internal sealed {{query}}
            internal static partial class ListMapper
            {
                {{attribute}}
                internal static {{modifier}} ListQuery {{mapper}}
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        var actions = await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic);

        actions.Count.ShouldBe(canFix ? 1 : 0);
    }

    [Theory(DisplayName = "Constructor replacement preserves contextual interpolated string handler arguments")]
    [InlineData("$\"value {value}\"", false)]
    [InlineData("new QueryText(1, 1, prefix)", true)]
    public async Task MapperFixPreservesInterpolatedHandlerBinding(string argument, bool canFix)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        var endpoint = workspace.AddEndpoint(EndpointClass, $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, Handle);
            private static Task<Result> Handle(IMediator bus, string prefix, string value, CancellationToken token) =>
                bus.QueryAsync(new ListQuery(prefix, {{argument}}), token);
            """);
        workspace.Add("Features/Widgets/Read/List/ListMapper.cs", """
            using System.Runtime.CompilerServices;
            namespace Sample.Presentation.Features.Widgets.Read.List;
            [InterpolatedStringHandler]
            internal struct QueryText
            {
                public QueryText(int literalLength, int formattedCount) { }
                public QueryText(int literalLength, int formattedCount, string prefix) { }
                public void AppendLiteral(string literal) { }
                public void AppendFormatted<T>(T value) { }
            }
            internal sealed class ListQuery : IQuery<Result>
            {
                public ListQuery(string prefix, [InterpolatedStringHandlerArgument(nameof(prefix))] QueryText value) { }
            }
            internal static class ListMapper
            {
                internal static ListQuery ToQuery(string prefix, QueryText value) => new(prefix, value);
            }
            """);
        var diagnostic = (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(MapperDiagnostic);
        (await HttpWorkspace.ActionsAsync(workspace.Project.GetDocument(endpoint.Id)!, diagnostic)).Count.ShouldBe(canFix ? 1 : 0);
    }
}
