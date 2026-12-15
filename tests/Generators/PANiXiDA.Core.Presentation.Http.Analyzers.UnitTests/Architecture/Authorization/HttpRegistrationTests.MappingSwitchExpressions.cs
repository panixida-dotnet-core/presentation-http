using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Numeric switch selectors use the converted argument type")]
    [InlineData("long", "1", "1", false, false, true)]
    [InlineData("long", "2", "1", false, false, false)]
    [InlineData("long", "1", "1", true, false, true)]
    [InlineData("long", "2", "1", true, false, false)]
    [InlineData("long", "1", "1", false, true, true)]
    [InlineData("long", "2", "1", true, true, false)]
    [InlineData("long?", "1", "1", true, false, true)]
    [InlineData("long?", "1", "1", true, false, true, "long")]
    [InlineData("long?", "null", "null", true, false, true, "int?")]
    [InlineData("long?", "null", "null", false, false, true)]
    [InlineData("long", "Environment.TickCount", "1", false, false, true)]
    [InlineData("SwitchCode?", "0", "SwitchCode.Zero", false, false, true)]
    [InlineData("double", "1", "1d", true, true, true)]
    [InlineData("byte", "1", "1", false, false, true)]
    [InlineData("long", "'A'", "65", true, true, true, "char")]
    [InlineData("nint", "1", "1", true, false, true)]
    [InlineData("nuint", "1u", "1", true, false, true, "uint")]
    public async Task BoundNumericSwitchRegistration(string type, string argument, string label, bool forward, bool expression, bool missing,
        string forwardType = "int")
    {
        var call = forward ? "Forward" : "Register";
        var forwarder = forward ? $"private static void Forward(EndpointMapBuilder builder, {forwardType} code) => Register(builder, code);" : string.Empty;
        var registration = expression
            ? $$"""_ = code switch { {{label}} => ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent), _ => null };"""
            : $$"""switch (code) { case {{label}}: ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent); break; }""";
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => {{call}}(builder, {{argument}});

            {{forwarder}}

            private enum SwitchCode : byte { Zero }

            private static void Register(EndpointMapBuilder builder, {{type}} code)
            {
                {{registration}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "An unknown switch conversion keeps possible registrations reachable")]
    [InlineData("(object)code", "257")]
    [InlineData("unchecked((byte)code)", "1")]
    [InlineData("(byte)new Code(code)", "1")]
    [InlineData("code + Environment.TickCount", "257")]
    public async Task BoundUnknownConversionSwitchRegistration(string selector, string label)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, 257);

            private readonly record struct Code(int Value)
            {
                public static implicit operator byte(Code code) => (byte)code.Value;
            }

            private static void Register(EndpointMapBuilder builder, int code)
            {
                switch ({{selector}})
                {
                    case {{label}}: builder.MapGet(builder.Route, TypedResults.NoContent); break;
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe([HttpDiagnosticIds.Authorization]);
    }

    [Theory(DisplayName = "Bound switch selectors control whether statements after the switch can execute")]
    [InlineData("1", "int", "long", "code", "case 1: return;", false)]
    [InlineData("2", "int", "long", "code", "case 1: return;", true)]
    [InlineData("1", "int", "long", "code", "case 1: break;", true)]
    [InlineData("true", "bool", "bool", "!code", "case false: return;", false)]
    [InlineData("false", "bool", "bool", "!code", "case false: return;", true)]
    [InlineData("Environment.TickCount", "int", "long", "code", "case 1: return; default: return;", false)]
    [InlineData("Environment.TickCount", "int", "long", "code", "case 1: break; default: return;", true)]
    [InlineData("Environment.TickCount", "int", "long", "code", "case 1: return;", true)]
    public async Task RegistrationAfterBoundSwitchExit(string argument, string inputType, string selectorType, string selector, string sections, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Forward(builder, {{argument}});

            private static void Forward(EndpointMapBuilder builder, {{inputType}} code) => Register(builder, code);

            private static void Register(EndpointMapBuilder builder, {{selectorType}} code)
            {
                switch ({{selector}}) { {{sections}} }
                ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A bound switch expression checks reachable registrations in the selector, guards and arms")]
    [InlineData("false", "enabled", "true", false)]
    [InlineData("true", "enabled", "true", true)]
    [InlineData("Enabled", "enabled", "true", true)]
    [InlineData("false", "true", "enabled", false)]
    [InlineData("true", "true", "enabled", true)]
    [InlineData("Enabled", "true", "enabled", true)]
    [InlineData("false", "enabled", "Record(builder)", false, true)]
    [InlineData("true", "enabled", "Record(builder)", true, true)]
    [InlineData("false", "Record(builder)", "enabled", true)]
    public async Task BoundSwitchExpressionRegistrations(string argument, string selector, string guard, bool missing,
        bool firstRouteAuthorized = false)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        var firstRoutePolicy = firstRouteAuthorized ? ".AllowAnonymous()" : string.Empty;
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static bool Enabled => Environment.TickCount > 0;

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                _ = ({{selector}}) switch
                {
                    true when {{guard}} => ((IEndpointRouteBuilder)builder).MapGet("/first", TypedResults.NoContent){{firstRoutePolicy}},
                    _ => ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent).RequireAuthorization()
                };
            }

            private static bool Record(EndpointMapBuilder builder)
            {
                ((IEndpointRouteBuilder)builder).MapGet("/record", TypedResults.NoContent);
                return false;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A known switch guard limits registrations even with an unknown selector")]
    [InlineData("false", "enabled", 0)]
    [InlineData("true", "enabled", 1)]
    [InlineData("true", "!enabled", 0)]
    [InlineData("false", "Record(builder) && enabled", 1)]
    public async Task BoundGuardsForUnknownSwitchSelector(string argument, string guard, int missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                switch (Environment.TickCount)
                {
                    case 1 when {{guard}}: ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent); break;
                }
            }

            private static bool Record(EndpointMapBuilder builder)
            {
                ((IEndpointRouteBuilder)builder).MapGet("/guard", TypedResults.NoContent);
                return true;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(Enumerable.Repeat(HttpDiagnosticIds.Authorization, missing));
    }
}
