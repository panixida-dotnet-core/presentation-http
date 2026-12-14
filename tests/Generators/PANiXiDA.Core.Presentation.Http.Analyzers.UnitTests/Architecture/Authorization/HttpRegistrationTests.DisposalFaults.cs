using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "Disposal faults matter when disposal can run before authorization")]
    [InlineData("using (new Validator()) { }", true)]
    [InlineData("using (IDisposable resource = new Validator()) { }", true)]
    [InlineData("using (new ExplicitValidator()) { }", true)]
    [InlineData("using (new PatternValidator()) { }", true)]
    [InlineData("using (new OptionalValidator()) { }", true)]
    [InlineData("using (new SafeOptionalValidator()) { }", false)]
    [InlineData("{ using var resource = new SafeOptionalValidator(); }", false)]
    [InlineData("using (new ExplicitPatternValidator()) { }", true)]
    [InlineData("using (new OtherReturnTypeValidator()) { }", true)]
    [InlineData("using (new ExtendedValidator()) { }", true)]
    [InlineData("using (new InheritableValidator()) { }", true)]
    [InlineData("using (new SafeValidator()) { }", false)]
    [InlineData("using (CreateOpaqueValidator()) { }", false)]
    [InlineData("using ((Validator?)null) { }", false)]
    [InlineData("{ using var resource = new Validator(); }", true)]
    [InlineData("using var resource = new Validator();", false)]
    [InlineData("using (Validator first = new(), second = new()) { }", true)]
    [InlineData("using (new Validator()) { route.RequireAuthorization(); }", false, true)]
    [InlineData("using (new ConstructorFaultValidator()) { route.RequireAuthorization(); }", true, true)]
    public async Task AuthorizationAfterDisposal(string disposal, bool missing, bool policyInUsing = false)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.Add("Features/Widgets/Read/List/ExtendedValidator.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal ref struct ExtendedValidator : IDisposable
            {
                void IDisposable.Dispose() => throw new InvalidOperationException();
            }

            internal static class ValidatorExtensions
            {
                public static void Dispose(this ExtendedValidator value) { }
            }
            """);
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
                {{disposal}}
                {{(policyInUsing ? "" : "route.RequireAuthorization();")}}
            }

            private sealed class Validator : IDisposable
            {
                public void Dispose() => throw new InvalidOperationException();
            }

            private class InheritableValidator : IDisposable
            {
                public void Dispose() => throw new InvalidOperationException();
            }

            private sealed class ExplicitValidator : IDisposable
            {
                void IDisposable.Dispose() => throw new InvalidOperationException();
            }

            private ref struct PatternValidator
            {
                public void Dispose() => throw new InvalidOperationException();
            }

            private ref struct OptionalValidator
            {
                public void Dispose(bool fail = true)
                {
                    if (fail) throw new InvalidOperationException();
                }
            }

            private ref struct SafeOptionalValidator
            {
                public void Dispose(bool fail = false)
                {
                    if (fail) throw new InvalidOperationException();
                }
            }

            private ref struct ExplicitPatternValidator : IDisposable
            {
                void IDisposable.Dispose() => throw new InvalidOperationException();
            }

            private ref struct OtherReturnTypeValidator : IDisposable
            {
                public int Dispose() => 0;

                void IDisposable.Dispose() => throw new InvalidOperationException();
            }

            private sealed class SafeValidator : IDisposable
            {
                public void Dispose() { }
            }

            private sealed class ConstructorFaultValidator : IDisposable
            {
                public ConstructorFaultValidator() => throw new InvalidOperationException();

                public void Dispose() { }
            }

            private static extern IDisposable CreateOpaqueValidator();
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
