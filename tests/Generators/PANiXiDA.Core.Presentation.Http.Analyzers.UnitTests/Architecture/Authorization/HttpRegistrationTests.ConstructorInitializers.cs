using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Instance initializers can fault before a mapping helper applies authorization")]
    [InlineData("private readonly int number = Validate(true);", "public Validator() { }", true)]
    [InlineData("private readonly int number = Validate(false);", "public Validator() { }", false)]
    [InlineData("public int Number { get; } = Validate(true);", "public Validator() { }", true)]
    [InlineData("private event Action Callback = CreateCallback();", "public Validator() { }", true)]
    [InlineData("private static readonly int s_number = Validate(false);", "public Validator() { }", false)]
    [InlineData("private readonly int number = Validate(true);", "public Validator() : this(0) { } private Validator(int number) { }", true)]
    [InlineData("private readonly int number = Validate(true);", "", true)]
    [InlineData("private readonly int number = Validate(false);", "", false)]
    public async Task AuthorizationAfterConstructorInitializer(string member, string constructor, bool missing)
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
                catch { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                _ = new Validator();
                route.RequireAuthorization();
            }

            private sealed class Validator
            {
                {{member}}
                {{constructor}}
            }

            private static int Validate(bool fail) => fail ? throw new InvalidOperationException() : 0;
            private static Action CreateCallback() => throw new InvalidOperationException();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A synthesized constructor executes the selected source base constructor")]
    [InlineData("protected BaseValidator() => throw new InvalidOperationException();", true)]
    [InlineData("protected BaseValidator(bool fail = true) { if (fail) throw new InvalidOperationException(); }", true)]
    [InlineData("protected BaseValidator(bool fail = false) { if (fail) throw new InvalidOperationException(); }", false)]
    [InlineData("protected BaseValidator(params int[] values) => throw new InvalidOperationException();", true)]
    [InlineData("protected BaseValidator() { } protected BaseValidator(bool fail = true) => throw new InvalidOperationException();", false)]
    [InlineData("protected BaseValidator(bool fail = false) { } protected BaseValidator(params int[] values) => throw new InvalidOperationException();", false)]
    [InlineData("private BaseValidator() => throw new InvalidOperationException(); protected BaseValidator(bool fail = false) { }", false)]
    [InlineData("protected BaseValidator(int value) => throw new InvalidOperationException(); protected BaseValidator(bool fail = false) { }", false)]
    [InlineData("protected BaseValidator() => throw new InvalidOperationException();", true, "public Validator() { }")]
    public async Task AuthorizationAfterSynthesizedBaseConstructor(string constructors, bool missing, string entryConstructor = "")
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
                catch { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                _ = new Validator();
                route.RequireAuthorization();
            }

            private sealed class Validator : IntermediateValidator
            {
                {{entryConstructor}}
            }

            private class IntermediateValidator : BaseValidator;

            private class BaseValidator
            {
                {{constructors}}
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Fact(DisplayName = "A compiler-generated record copy does not execute a parameterless base constructor")]
    public async Task AuthorizationAfterRecordCopy()
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", """
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route);
                }
                catch { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                var value = new Value(false);
                _ = Value.Copy(value);
                route.RequireAuthorization();
            }

            private record BaseValue
            {
                protected BaseValue() => throw new InvalidOperationException();
                protected BaseValue(bool fail) { if (fail) throw new InvalidOperationException(); }
            }

            private sealed record Value : BaseValue
            {
                public Value(bool fail) : base(fail) { }
                public static Value Copy(Value value) => new(value);
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.ShouldBeEmpty();
    }
}
