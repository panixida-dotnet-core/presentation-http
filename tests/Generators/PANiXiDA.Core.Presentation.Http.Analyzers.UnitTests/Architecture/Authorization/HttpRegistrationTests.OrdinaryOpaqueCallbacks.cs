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
    [InlineData("var targets = new[] { builder }; var alias = targets; Array.ConvertAll(alias, Register);", true, false)]
    [InlineData("var targets = new[] { builder }; Forward(targets, RegisterAction);", true, false)]
    [InlineData("var targets = new[] { builder }; Array.ForEach<IEndpointRouteBuilder>(targets, RegisterRouter); Array.ConvertAll(targets, Register);", true, false)]
    [InlineData("Array.ForEach<IEndpointRouteBuilder>(new[] { builder }, RegisterRouter);", false, true)]
    [InlineData("var targets = new[] { builder }; targets[0] = OtherBuilder; Array.ConvertAll(targets, Register);", true, true)]
    [InlineData("var targets = new[] { builder }; Array.Copy(new[] { OtherBuilder }, targets, 1); Array.ConvertAll(targets, Register);", true, true)]
    [InlineData("ForwardMutated(new[] { builder }, RegisterAction);", true, true)]
    [InlineData("foreach (var targets in RuntimeBatches) Array.ConvertAll(targets, Register);", true, true)]
    [InlineData("var targets = new[] { builder }; Escape(targets); Array.ConvertAll(targets, Register);", true, true)]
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
            private static void RegisterRouter(IEndpointRouteBuilder target) => target.MapGet("/router", TypedResults.NoContent);

            private static RouteHandlerBuilder RegisterProtected(EndpointMapBuilder target) => Register(target).AllowAnonymous();

            private static extern void InvokeOpaque(Converter<EndpointMapBuilder, RouteHandlerBuilder> callback);
            private static extern void Escape(EndpointMapBuilder[] targets);

            private static void Forward(EndpointMapBuilder[] targets, Action<EndpointMapBuilder> callback) =>
                Array.ForEach(targets, callback);

            private static void ForwardMutated(EndpointMapBuilder[] targets, Action<EndpointMapBuilder> callback)
            {
                targets[0] = OtherBuilder;
                Array.ForEach(targets, callback);
            }

            private static extern EndpointMapBuilder OtherBuilder { get; }
            private static extern EndpointMapBuilder[] RuntimeBuilders { get; }
            private static extern EndpointMapBuilder[][] RuntimeBatches { get; }
            private static extern OpaqueRegistrar UnknownRegistrar { get; }

            private abstract class OpaqueRegistrar
            {
                internal abstract RouteHandlerBuilder Register(EndpointMapBuilder target);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "An external callback keeps its authorization scope across source types")]
    [InlineData("RegistrationHelpers.Register(builder).AllowAnonymous(); Array.ConvertAll(new[] { builder }, RegistrationHelpers.Register);", true)]
    [InlineData("builder.Group.RequireAuthorization(); RegistrationHelpers.Register(builder); Array.ConvertAll(new[] { builder }, RegistrationHelpers.Register);", false)]
    [InlineData("Array.ConvertAll(new[] { builder }, RegistrationHelpers.Register);", true)]
    [InlineData("Array.ConvertAll(new[] { builder }, RegistrationHelpers.RegisterProtected);", false)]
    public async Task AuthorizationForCallbackInAnotherType(string mapping, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.Add("RegistrationHelpers.cs", """
            internal static class RegistrationHelpers
            {
                internal static RouteHandlerBuilder Register(EndpointMapBuilder target) =>
                    target.MapGet(target.Route, TypedResults.NoContent);

                internal static RouteHandlerBuilder RegisterProtected(EndpointMapBuilder target) =>
                    Register(target).AllowAnonymous();
            }
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{mapping}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "An ordinary callback checks each paginated handler received from an array")]
    [InlineData("Array.ForEach<Func<PaginationParameters, SortingParameters, IResult>>(action: Register, array: [ReadPage]);", false)]
    [InlineData("Array.ForEach<Func<PaginationParameters, SortingParameters, IResult>>(action: Register, array: [ReadPage, RuntimeHandler]);", true)]
    [InlineData("var handlers = new Func<PaginationParameters, SortingParameters, IResult>[] { ReadPage }; Array.ForEach(handlers, Register);", false)]
    [InlineData("var handlers = new Func<PaginationParameters, SortingParameters, IResult>[] { ReadPage }; Forward(handlers, Register);", false)]
    [InlineData("var handlers = new Func<PaginationParameters, SortingParameters, IResult>[] { ReadPage }; handlers[0] = RuntimeHandler; Array.ForEach(handlers, Register);", true)]
    public async Task PaginationForOrdinaryOpaqueCallbacks(string invocation, bool unresolved)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Register(ReadPage);
                {{invocation}}
            }

            private static void Forward(Func<PaginationParameters, SortingParameters, IResult>[] handlers, Action<Func<PaginationParameters, SortingParameters, IResult>> callback) =>
                Array.ForEach(handlers, callback);

            private static void Register(Func<PaginationParameters, SortingParameters, IResult> handler) =>
                CurrentBuilder.MapGet(CurrentBuilder.Route, handler).AllowAnonymous().Produces<PaginationResult<string>>();

            private static IResult ReadPage(PaginationParameters parameters, SortingParameters sorting) =>
                TypedResults.Ok((PaginationResult<string>)null!);

            private static extern EndpointMapBuilder CurrentBuilder { get; }
            private static extern Func<PaginationParameters, SortingParameters, IResult> RuntimeHandler { get; }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(unresolved ? [HttpDiagnosticIds.Pagination] : []);
    }
}
