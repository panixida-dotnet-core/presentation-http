using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Architecture.Declarations;

public sealed partial class HttpEndpointTypeAnalyzerTests
{
    private const string MediatorSlice = "Sample.Presentation.Features.Widgets.Read.List";
    private const string MapperCommand = "ListMapper.ToCommand()";
    private const string MapperQuery = "ListMapper.ToQuery()";
    private const string OtherSliceCommand = "OtherSlice.OtherMapper.ToCommand()";
    private const string OtherFolderCommand = "OutOfFolderMapper.ToCommand()";
    private const string NewCommand = "new ListCommand()";
    private const string NewQuery = "new ListQuery()";

    [Theory(DisplayName = "Authored mediator calls bind their command and query by parameter even with reordered named arguments")]
    [InlineData(false, MapperCommand, MapperQuery, null)]
    [InlineData(true, MapperCommand, MapperQuery, null)]
    [InlineData(false, NewCommand, MapperQuery, NewCommand)]
    [InlineData(true, NewCommand, MapperQuery, NewCommand)]
    [InlineData(false, MapperCommand, NewQuery, NewQuery)]
    [InlineData(true, MapperCommand, NewQuery, NewQuery)]
    [InlineData(true, OtherSliceCommand, MapperQuery, OtherSliceCommand)]
    [InlineData(true, OtherFolderCommand, MapperQuery, OtherFolderCommand)]
    public async Task MediatorArguments(bool named, string command, string query, string? violation)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.Add(WidgetsScenario + SourceExtension, MediatorSource(named, command, query));
        AddForeignMappers(workspace);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        MediatorLocations(diagnostics).ShouldBe(violation is null ? [] : [violation]);
    }

    [Theory(DisplayName = "Generated file and incremental generator endpoint calls enforce the same semantic mediator contract")]
    [InlineData(false, MapperCommand, MapperQuery, null)]
    [InlineData(false, NewCommand, MapperQuery, NewCommand)]
    [InlineData(false, MapperCommand, NewQuery, NewQuery)]
    [InlineData(false, OtherSliceCommand, MapperQuery, OtherSliceCommand)]
    [InlineData(true, MapperCommand, MapperQuery, null)]
    [InlineData(true, NewCommand, MapperQuery, NewCommand)]
    [InlineData(true, MapperCommand, NewQuery, NewQuery)]
    [InlineData(true, OtherSliceCommand, MapperQuery, OtherSliceCommand)]
    public async Task GeneratedMediatorArguments(bool useGenerator, string command, string query, string? violation)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        AddForeignMappers(workspace);
        var compilation = await CompileAsync(workspace, useGenerator, ("Generated/Arbitrary" + GeneratedExtension, MediatorSource(true, command, query)));
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation, workspace.Project.AnalyzerOptions);

        MediatorLocations(diagnostics).ShouldBe(violation is null ? [] : [violation]);
    }

    private static IEnumerable<string> MediatorLocations(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Where(diagnostic => diagnostic.Id is HttpDiagnosticIds.MediatorMapping or "AD0001").Select(Identifier);

    private static string MediatorSource(bool named, string command, string query)
    {
        var sendArguments = named ? $"cancellationToken: token, command: {command}" : $"{command}, token";
        var queryArguments = named ? $"cancellationToken: token, query: {query}" : $"{query}, token";
        return $$"""
            namespace {{MediatorSlice}};

            internal sealed class ListEndpoint : IEndpoint<WidgetsEndpoints>
            {
                public string Route => "/";
                public string Name => "ListWidgets";
                public string Summary => "List widgets";
                public void Map(EndpointMapBuilder builder) { }

                private static Task<Result> Send(IMediator bus, CancellationToken token) => bus.SendAsync({{sendArguments}});

                private static Task<Result> Query(IMediator bus, CancellationToken token)
                {
                    Task<Result> Call() => bus.QueryAsync({{queryArguments}});
                    return Call();
                }

                private static Task<Result>? Unrelated(IForeignMediator? bus, CancellationToken token) =>
                    bus?.SendAsync(cancellationToken: token, command: new ListCommand());
            }

            internal interface IForeignMediator
            {
                Task<Result> SendAsync(ICommand<Result> command, CancellationToken cancellationToken);
            }

            internal sealed record ListCommand : ICommand<Result>;
            internal sealed record ListQuery : IQuery<Result>;

            internal static class ListMapper
            {
                internal static ListCommand ToCommand() => new();
                internal static ListQuery ToQuery() => new();
            }
            """;
    }

    private static void AddForeignMappers(HttpWorkspace workspace)
    {
        workspace.Add("Features/Widgets/Write/Other/OtherMapper.cs", $$"""
            using {{MediatorSlice}};

            namespace OtherSlice;

            internal static class OtherMapper
            {
                internal static ListCommand ToCommand() => new();
            }
            """);
        workspace.Add("Features/Widgets/Read/Sibling/OutOfFolderMapper.cs", $$"""
            namespace {{MediatorSlice}};

            internal static class OutOfFolderMapper
            {
                internal static ListCommand ToCommand() => new();
            }
            """);
    }
}
