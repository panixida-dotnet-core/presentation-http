using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Record copying can fault before authorization")]
    [InlineData("_ = new FailingCopy() with { };", true)]
    [InlineData("_ = new FailingCopy() with { Policy = route.RequireAuthorization() };", true)]
    [InlineData("_ = new InheritedCopy() with { };", true)]
    [InlineData("SafeBase value = new DerivedFailure(); _ = value with { };", true)]
    [InlineData("SafeBase value = new SafeBase(); _ = value with { };", false)]
    [InlineData("_ = LoadParent() with { };", true)]
    [InlineData("_ = Load() with { };", false)]
    [InlineData("_ = new ValueRecord() with { };", false)]
    [InlineData("_ = new ValueRecord(default);", true)]
    [InlineData("_ = new { Value = 1 } with { Value = 2 };", false)]
    [InlineData("try { _ = new FailingCopy() with { }; } catch (InvalidOperationException) { }", false)]
    [InlineData("var value = (FailingCopy)null!; _ = value with { };", false)]
    public async Task AuthorizationAfterWithExpression(string copy, bool missing)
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
                {{copy}}
                route.RequireAuthorization();
            }

            private record FailingCopy
            {
                public RouteHandlerBuilder? Policy { get; init; }

                public FailingCopy() { }

                protected FailingCopy(FailingCopy other)
                {
                    throw new InvalidOperationException();
                }
            }

            private sealed record InheritedCopy : FailingCopy;

            private record SafeBase
            {
                public SafeBase() { }
                public SafeBase(int tag) { }
                public SafeBase(in SafeBase other) { }
            }

            private sealed record DerivedFailure : SafeBase
            {
                public DerivedFailure() { }

                private DerivedFailure(DerivedFailure other) : base(other)
                {
                    throw new InvalidOperationException();
                }
            }

            private sealed record SafeCopy
            {
                private static int Initialize() => throw new InvalidOperationException();

                public int Value { get; } = Initialize();

                private SafeCopy(SafeCopy other) => Value = other?.Value ?? 0;
            }

            private record struct ValueRecord
            {
                public ValueRecord(ValueRecord other) => throw new InvalidOperationException();
            }

            private static extern SafeCopy Load();
            private static extern FailingCopy LoadParent();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
