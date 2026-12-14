using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "User-defined short-circuit truth tests can throw before authorization")]
    [InlineData("new AndToken() && new AndToken()", true)]
    [InlineData("new OrToken() || new OrToken()", true)]
    [InlineData("new AndToken() || new AndToken()", false)]
    [InlineData("new OrToken() && new OrToken()", false)]
    [InlineData("new AndToken() & new AndToken()", false)]
    [InlineData("new OrToken() | new OrToken()", false)]
    [InlineData("Environment.TickCount > 0 && Environment.ProcessorCount > 0", false)]
    [InlineData("Environment.TickCount > 0 || Environment.ProcessorCount > 0", false)]
    [InlineData("new DerivedToken() && new DerivedToken()", true)]
    [InlineData("new NullableToken() && new NullableToken()", true)]
    [InlineData("UseAbstractTruth(new ConcreteToken())", false)]
    [InlineData("new ShortCircuitToken() && ThrowRight()", false)]
    [InlineData("new ShortCircuitToken() || ThrowRight()", true)]
    public async Task AuthorizationAfterTruthOperator(string expression, bool missing)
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
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route)
            {
                _ = {{expression}};
                route.RequireAuthorization();
            }

            private readonly struct AndToken
            {
                public static bool operator true(AndToken token) => false;
                public static bool operator false(AndToken token) => throw new InvalidOperationException();
                public static AndToken operator &(AndToken left, AndToken right) => left;
                public static AndToken operator |(AndToken left, AndToken right) => left;
            }

            private readonly struct OrToken
            {
                public static bool operator true(OrToken token) => throw new InvalidOperationException();
                public static bool operator false(OrToken token) => false;
                public static OrToken operator &(OrToken left, OrToken right) => left;
                public static OrToken operator |(OrToken left, OrToken right) => left;
            }

            private class BaseToken
            {
                public static bool operator true(BaseToken token) => false;
                public static bool operator false(BaseToken token) => throw new InvalidOperationException();
            }

            private sealed class DerivedToken : BaseToken
            {
                public static bool op_False(DerivedToken token) => false;
                public static DerivedToken operator &(DerivedToken left, DerivedToken right) => left;
            }

            private readonly struct NullableToken
            {
                public static bool operator true(NullableToken? token) => false;
                public static bool operator false(NullableToken? token) => throw new InvalidOperationException();
                public static NullableToken operator &(NullableToken left, NullableToken right) => left;
            }

            private interface ITruth<T> where T : ITruth<T>
            {
                static abstract bool operator true(T token);
                static abstract bool operator false(T token);
            }

            private interface IConditional<T> : ITruth<T> where T : IConditional<T>
            {
                static abstract T operator &(T left, T right);
            }

            private readonly struct ConcreteToken : IConditional<ConcreteToken>
            {
                public static bool operator true(ConcreteToken token) => true;
                public static bool operator false(ConcreteToken token) => false;
                public static ConcreteToken operator &(ConcreteToken left, ConcreteToken right) => left;
            }

            private readonly struct ShortCircuitToken
            {
                public static bool operator true(ShortCircuitToken token) => false;
                public static bool operator false(ShortCircuitToken token) => true;
                public static ShortCircuitToken operator &(ShortCircuitToken left, ShortCircuitToken right) => throw new InvalidOperationException();
                public static ShortCircuitToken operator |(ShortCircuitToken left, ShortCircuitToken right) => left;
            }

            private static ShortCircuitToken ThrowRight() => throw new InvalidOperationException();

            private static T UseAbstractTruth<T>(T token) where T : IConditional<T> => token && token;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
