using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Only feasible targets of an opaque callback are checked in that context")]
    [InlineData("choose ? Register : Ignore", true)]
    [InlineData("false ? Register : Ignore", false)]
    [InlineData("choose switch { true => Register, _ => Ignore }", true)]
    [InlineData("false switch { true => Register, _ => Ignore }", false)]
    [InlineData("optional ?? (Converter<int, RouteHandlerBuilder>)Register", true)]
    [InlineData("ignore ?? (Converter<int, RouteHandlerBuilder>)Register", false)]
    [InlineData("ignore = Register", true)]
    [InlineData("SelectCallback()", true)]
    public async Task AuthorizationForSelectedOpaqueCallbacks(string callback, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                bool choose = Environment.TickCount > 0;
                Converter<int, RouteHandlerBuilder>? optional = choose ? null : Ignore;
                Converter<int, RouteHandlerBuilder> ignore = Ignore;
                Register(0).AllowAnonymous();
                Array.ConvertAll<int, RouteHandlerBuilder>(new[] { 0 }, {{callback}});

                RouteHandlerBuilder Register(int index) => builder.MapGet(builder.Route, TypedResults.NoContent);
                RouteHandlerBuilder Ignore(int index) => throw new NotSupportedException();

                Converter<int, RouteHandlerBuilder> SelectCallback()
                {
                    if (choose) return Register;
                    return Ignore;
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "An opaque delegate argument can represent a separate invocation")]
    [InlineData("InvokeDelegate(register);", true)]
    [InlineData("InvokeMulticastDelegate(register);", true)]
    [InlineData("InvokeGeneric(register);", true)]
    [InlineData("InvokeUnconstrained(register);", true)]
    [InlineData("GC.KeepAlive(register);", false)]
    [InlineData("_ = Task.FromResult(register);", false)]
    [InlineData("ConsumeUntypedArguments(__arglist(register));", false)]
    public async Task AuthorizationForCallbackParameter(string use, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                Func<RouteHandlerBuilder> register = () => builder.MapGet(builder.Route, TypedResults.NoContent);
                register().AllowAnonymous();
                {{use}}
            }

            private static extern void InvokeDelegate(Delegate callback);
            private static extern void InvokeMulticastDelegate(MulticastDelegate callback);
            private static extern void InvokeGeneric<TDelegate>(TDelegate callback) where TDelegate : Delegate;
            private static extern void InvokeUnconstrained<T>(T callback);
            private static extern void ConsumeUntypedArguments(__arglist);
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "An opaque callback may pass another callback that is already invoked directly")]
    [InlineData("RouteHandlerBuilder Register(int index) => builder.MapGet(builder.Route, TypedResults.NoContent);", "Array.ForEach(new[] { 0 }, _ => Array.ConvertAll(new[] { 0 }, Register));", true)]
    [InlineData("RouteHandlerBuilder Register(int index) => builder.MapGet(builder.Route, TypedResults.NoContent);", "Array.ForEach(new[] { 0 }, _ => { builder.Group.RequireAuthorization(); Array.ConvertAll(new[] { 0 }, Register); });", false)]
    [InlineData("RouteHandlerBuilder Register(int index) { if (index > 0) Array.ConvertAll(RuntimeIndices, Register); return builder.MapGet(builder.Route, TypedResults.NoContent); }", "Register(1).AllowAnonymous();", true)]
    [InlineData("RouteHandlerBuilder Register(int index) { if (index > 0) Array.ConvertAll<int, RouteHandlerBuilder>(RuntimeIndices, index > 1 ? Register : Ignore); return builder.MapGet(builder.Route, TypedResults.NoContent); } RouteHandlerBuilder Ignore(int index) => throw new NotSupportedException();", "Register(2).AllowAnonymous();", true)]
    public async Task AuthorizationForForwardedOpaqueCallbacks(string register, string externalUse, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                {{register}}
                Register(0).AllowAnonymous();
                {{externalUse}}
            }

            private static int[] RuntimeIndices => throw new NotSupportedException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
