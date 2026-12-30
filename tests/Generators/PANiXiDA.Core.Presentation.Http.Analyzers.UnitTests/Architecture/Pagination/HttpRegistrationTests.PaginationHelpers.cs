using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string PageMetadata = ".Produces<PaginationResult<string>>()";

    [Theory(DisplayName = "Caller metadata applies to the route returned by that specific helper invocation")]
    [InlineData("EndpointMapBuilder", PageMetadata, false)]
    [InlineData("EndpointMapBuilder", "", true)]
    [InlineData("IEndpointRouteBuilder", PageMetadata, false)]
    [InlineData("IEndpointRouteBuilder", "", true)]
    public async Task PaginationMetadataOnReturnedRoutes(string receiver, string secondMetadata, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Register(builder, "/first").Produces<PaginationResult<string>>();
                Register(builder, "/second"){{secondMetadata}};
            }

            private static RouteHandlerBuilder Register({{receiver}} routes, string route) =>
                routes.MapGet(route, Handle);

            private static Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                Task.FromResult<IResult>(TypedResults.Ok((PaginationResult<string>)null!));
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }

    [Fact(DisplayName = "Pagination recognizes a returned route from an invoked local delegate")]
    public async Task PaginationOnReturnedDelegateRoute()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                Func<RouteHandlerBuilder> map = () => builder.MapGet(builder.Route, Handle);
                map().Produces<PaginationResult<string>>();
            }

            private static Task<IResult> Handle([AsParameters] PaginationParameters paging, [AsParameters] SortingParameters sorting) =>
                Task.FromResult<IResult>(TypedResults.Ok((PaginationResult<string>)null!));
            """);

        (await HttpWorkspace.AnalyzeAsync(workspace.Project)).ShouldBeEmpty();
    }

    [Theory(DisplayName = "A compilation reference resolves the method group and leaves the factory handler opaque")]
    [InlineData("Factory.Create()", PageMetadata, true)]
    [InlineData("Factory.Create()", "", true)]
    [InlineData("Factory.Handle", PageMetadata, false)]
    [InlineData("Factory.Handle", "", true)]
    public async Task PaginationFromReferencedFactory(string handler, string metadata, bool invalid)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup();
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => builder.MapGet(builder.Route, {{handler}}){{metadata}};
            """);
        var compilation = (await workspace.Project.GetCompilationAsync(HttpWorkspace.Token))!;
        var external = CSharpCompilation.Create("ReferencedFactory", [CSharpSyntaxTree.ParseText("""
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Microsoft.AspNetCore.Http.HttpResults;
            using PANiXiDA.Core.Application.Querying.Pagination;
            using PANiXiDA.Core.Application.Querying.Sorting;

            public static class Factory
            {
                public static Func<PaginationParameters, SortingParameters, Task<IResult>> Create() =>
                    (_, _) => Task.FromResult<IResult>(TypedResults.Ok((PaginationResult<string>)null!));

                public static Task<Ok<PaginationResult<string>>> Handle(PaginationParameters paging, SortingParameters sorting) =>
                    Task.FromResult(TypedResults.Ok((PaginationResult<string>)null!));
            }
            """, cancellationToken: HttpWorkspace.Token)], compilation.References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        external.GetDiagnostics(HttpWorkspace.Token).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var diagnostics = await HttpWorkspace.AnalyzeAsync(compilation.AddReferences(external.ToMetadataReference()), workspace.Project.AnalyzerOptions);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? [HttpDiagnosticIds.Pagination] : []);
    }
}
