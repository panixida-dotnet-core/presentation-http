using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private const string ThrowingTypeInitializer = "static Validator() => throw new InvalidOperationException();";

    [Theory(DisplayName = "A source type initializer can fault before an instance constructor applies authorization")]
    [InlineData(ThrowingTypeInitializer, "", true)]
    [InlineData(ThrowingTypeInitializer, "(TypeInitializationException)", true)]
    [InlineData(ThrowingTypeInitializer, "(InvalidOperationException)", false)]
    [InlineData(ThrowingTypeInitializer, "(TypeInitializationException)", true, "")]
    [InlineData("static Validator() { try { throw new InvalidOperationException(); } catch (InvalidOperationException) { } }", "", false)]
    [InlineData("private static readonly int s_value = Fail(); static Validator() { }", "(TypeInitializationException)", true)]
    [InlineData(ThrowingTypeInitializer + " public static void Validate() { }", "(TypeInitializationException)", true, "", "Validator.Validate();")]
    [InlineData(ThrowingTypeInitializer + " public static void Validate() { }", "(InvalidOperationException)", false, "", "Validator.Validate();")]
    [InlineData(ThrowingTypeInitializer + " public static int Value => 0;", "(TypeInitializationException)", true, "", "_ = Validator.Value;")]
    [InlineData("public static readonly int Value = Fail();", "(TypeInitializationException)", true, "", "_ = Validator.Value;")]
    [InlineData("public static readonly int Value = Fail(); public static void Validate() => _ = Value;", "(TypeInitializationException)", true, "", "Validator.Validate();")]
    [InlineData(ThrowingTypeInitializer + " public const int Value = 0;", "(TypeInitializationException)", false, "", "_ = Validator.Value;")]
    [InlineData("static Validator() { Validate(); } public static void Validate() { }", "(TypeInitializationException)", false, "", "Validator.Validate();")]
    [InlineData("static Validator() { } public static void Validate() => Read(); private static void Read() { }", "(TypeInitializationException)", false, "", "Validator.Validate();")]
    [InlineData(ThrowingTypeInitializer + " public static RouteHandlerBuilder Route = null!;", "(TypeInitializationException)", false, "",
        "Validator.Route = route.RequireAuthorization();", "")]
    [InlineData(ThrowingTypeInitializer + " public static RouteHandlerBuilder Route = null!;", "(TypeInitializationException)", false, "",
        "(Validator.Route, _) = (route.RequireAuthorization(), 0);", "")]
    [InlineData(ThrowingTypeInitializer + " public void Validate() { }", "(TypeInitializationException)", true, "",
        "default(Validator).Validate();", "route.RequireAuthorization();", "struct")]
    public async Task AuthorizationAfterTypeInitializer(string members, string recovery, bool missing, string instanceConstructor = "public Validator() { }",
        string trigger = "_ = new Validator();", string authorization = "route.RequireAuthorization();", string type = "sealed class")
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route);
                }
                catch {{recovery}} { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                {{trigger}}
                {{authorization}}
            }

            private static int Fail() => throw new InvalidOperationException();

            private {{type}} Validator
            {
                {{instanceConstructor}}
                {{members}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
