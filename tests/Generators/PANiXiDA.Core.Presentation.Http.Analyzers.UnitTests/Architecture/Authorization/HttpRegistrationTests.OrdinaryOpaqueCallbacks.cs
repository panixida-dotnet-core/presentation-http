using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An ordinary method group retains its opaque invocation and its array element bindings")]
    [InlineData("Array.ConvertAll(new[] { builder }, Register);", false, true)]
    [InlineData("Array.ConvertAll(converter: Register, array: new[] { builder });", true, false)]
    [InlineData("Array.ConvertAll<EndpointMapBuilder, RouteHandlerBuilder>([builder, builder], Register);", true, false)]
    [InlineData("Array.ConvertAll(new[] { builder, OtherBuilder }, Register);", true, true)]
    [InlineData("Array.ConvertAll(RuntimeBuilders, Register);", true, true)]
    [InlineData("Array.ConvertAll(Array.Empty<EndpointMapBuilder>(), Register);", false, false)]
    [InlineData("Array.ConvertAll(new EndpointMapBuilder[0], Register);", false, false)]
    [InlineData("Array.ConvertAll<EndpointMapBuilder, RouteHandlerBuilder>([.. RuntimeBuilders], Register);", true, true)]
    [InlineData("Array.ForEach(new[] { builder }, RegisterAction);", true, false)]
    [InlineData("Array.ConvertAll(new[] { builder }, RegisterProtected);", false, false)]
    [InlineData("Array.Exists(new[] { builder }, candidate => { Register(candidate); return true; });", false, true)]
    [InlineData("Array.Exists(new[] { builder }, candidate => { RegisterProtected(candidate); return true; });", false, false)]
    [InlineData("Array.ConvertAll(new[] { builder }, UnknownRegistrar.Register);", false, false)]
    [InlineData("Array.ConvertAll<Func<int, bool>, int>([index => index > 0], (new[] { 0 }).Count);", false, false)]
    [InlineData("Array.ConvertAll(new[] { 0 }, ((Func<int, int>)(index => index)).Invoke);", false, false)]
    [InlineData("InvokeOpaque(Register);", false, true)]
    public async Task AuthorizationForOrdinaryOpaqueCallbacks(string invocation, bool hasGroupPolicy, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.Add("Linq.cs", "global using System.Linq;");
        var groupPolicy = hasGroupPolicy ? "builder.Group.RequireAuthorization();" : string.Empty;
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{groupPolicy}}
                Register(builder).AllowAnonymous();
                {{invocation}}
            }

            private static RouteHandlerBuilder Register(EndpointMapBuilder target) =>
                target.MapGet(target.Route, TypedResults.NoContent);

            private static void RegisterAction(EndpointMapBuilder target) => Register(target);

            private static RouteHandlerBuilder RegisterProtected(EndpointMapBuilder target) => Register(target).AllowAnonymous();

            private static extern void InvokeOpaque(Converter<EndpointMapBuilder, RouteHandlerBuilder> callback);

            private static extern EndpointMapBuilder OtherBuilder { get; }
            private static extern EndpointMapBuilder[] RuntimeBuilders { get; }
            private static extern OpaqueRegistrar UnknownRegistrar { get; }

            private abstract class OpaqueRegistrar
            {
                internal abstract RouteHandlerBuilder Register(EndpointMapBuilder target);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "An ordinary callback checks each paginated handler received from an array")]
    [InlineData("ReadPage", false)]
    [InlineData("ReadPage, RuntimeHandler", true)]
    public async Task PaginationForOrdinaryOpaqueCallbacks(string handlers, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Register(ReadPage);
                Array.ForEach<Func<PaginationParameters, IResult>>(action: Register, array: [{{handlers}}]);
            }

            private static void Register(Func<PaginationParameters, IResult> handler) =>
                CurrentBuilder.MapGet(CurrentBuilder.Route, handler).AllowAnonymous().Produces<PaginationResult<string>>();

            private static IResult ReadPage(PaginationParameters parameters) =>
                TypedResults.Ok((PaginationResult<string>)null!);

            private static extern EndpointMapBuilder CurrentBuilder { get; }
            private static extern Func<PaginationParameters, IResult> RuntimeHandler { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }
}
