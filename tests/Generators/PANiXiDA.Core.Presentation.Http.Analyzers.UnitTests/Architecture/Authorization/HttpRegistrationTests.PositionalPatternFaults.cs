using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A positional pattern inspects its selected Deconstruct method when it needs a value")]
    [InlineData("_ = new Validator() is (0, 0);", true, true)]
    [InlineData("_ = new Validator() is (0, _);", true, true)]
    [InlineData("_ = new Validator() is (_, _);", true, false)]
    [InlineData("_ = new Validator() is (0, 0);", false, false)]
    [InlineData("_ = ((Validator?)null) is (0, 0);", true, false)]
    [InlineData("_ = (object)new object() is Validator(0, 0);", true, false)]
    [InlineData("_ = (object)new Validator() is Validator(0, 0);", true, true)]
    [InlineData("_ = (object)new ValueValidator() is ValueValidator(0, 0);", true, true)]
    [InlineData("_ = (Validator)new ConvertedValidator() is (0, 0);", true, true)]
    [InlineData("_ = (0, 0) is (0, 0);", true, false)]
    [InlineData("switch (new Validator()) { case (0, 0) when !fail: break; }", true, true)]
    [InlineData("_ = new Validator() switch { (0, 0) when !fail => 1, _ => 0 };", true, true)]
    [InlineData("_ = (new Validator(), true) is ((0, 0), true);", true, true)]
    [InlineData("_ = (0, 0) is { Item1: 0, Item2: 0 };", true, false)]
    [InlineData("_ = fail is (0, 0);", true, true)]
    [InlineData("_ = fail is (0, 0);", false, false)]
    public async Task AuthorizationAfterPositionalPattern(string usePattern, bool throws, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route, fail: {{(throws ? "true" : "false")}});
                }
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route, bool fail)
            {
                {{usePattern}}
                route.RequireAuthorization();
            }

            private sealed class Validator
            {
                public void Deconstruct(out int left, out int right)
                {
                    {{(throws ? "throw new InvalidOperationException();" : "left = right = 0;")}}
                }
            }

            private readonly struct ValueValidator
            {
                public void Deconstruct(out int left, out int right) => throw new InvalidOperationException();
            }

            private sealed class ConvertedValidator
            {
                public static explicit operator Validator(ConvertedValidator value) => new();
            }
            """);
        workspace.Add("BooleanPositionalPattern.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal static class BooleanPositionalPattern
            {
                internal static void Deconstruct(this bool value, out int left, out int right)
                {
                    if (value) throw new InvalidOperationException();
                    left = right = 0;
                }
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
