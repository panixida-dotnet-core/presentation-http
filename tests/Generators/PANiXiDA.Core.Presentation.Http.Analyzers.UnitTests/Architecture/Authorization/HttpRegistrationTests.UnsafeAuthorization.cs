using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "An unsafe helper block can declare authorization on entry")]
    [InlineData("route.RequireAuthorization();", false)]
    [InlineData("if (skip) return; route.RequireAuthorization();", true)]
    [InlineData("Validate(); route.RequireAuthorization();", true)]
    [InlineData("fixed (byte* value = new byte[1]) { route.RequireAuthorization(); }", false)]
    [InlineData("fixed (byte* value = new byte[1]) { if (skip) return; route.RequireAuthorization(); }", true)]
    [InlineData("fixed (byte* value = ReadBuffer()) { route.RequireAuthorization(); }", true)]
    [InlineData("fixed (byte* value = new Buffer()) { route.RequireAuthorization(); }", false)]
    [InlineData("fixed (byte* value = new FaultingBuffer()) { route.RequireAuthorization(); }", true)]
    [InlineData("fixed (byte* value = (FaultingBuffer?)null) { route.RequireAuthorization(); }", false)]
    [InlineData("fixed (byte* value = &item) { route.RequireAuthorization(); }", false)]
    [InlineData("fixed (char* value = \"valid\") { route.RequireAuthorization(); }", false)]
    [InlineData("fixed (byte* value = true) { route.RequireAuthorization(); }", true)]
    [InlineData("fixed (byte* value = false) { route.RequireAuthorization(); }", false)]
    [InlineData("fixed (byte* value = 1) { route.RequireAuthorization(); }", false, "CS1929", "CS8385")]
    [InlineData("fixed (byte* value = new NoPinnableReference(1)) { route.RequireAuthorization(); }", false, "CS1929", "CS8385")]
    [InlineData("fixed (byte* value) { route.RequireAuthorization(); }", false, "CS0210")]
    public async Task AuthorizationInsideUnsafeBlock(string policy, bool missing, params string[] compilationErrors)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.Add("Features/Widgets/Read/List/PinningExtensions.cs", """
            namespace Sample.Presentation.Features.Widgets.Read.List;

            internal static class PinningExtensions
            {
                private static byte item;

                public static ref byte GetPinnableReference(this bool fail)
                {
                    if (fail) throw new InvalidOperationException();
                    return ref item;
                }
            }
            """);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route, skip: true);
                }
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route, bool skip)
            {
                unsafe
                {
                    {{policy}}
                }
            }

            private static byte item;

            private static void Validate() => throw new InvalidOperationException();

            private static byte[] ReadBuffer() => throw new InvalidOperationException();

            private sealed class Buffer
            {
                public ref byte GetPinnableReference() => ref item;
            }

            private sealed class FaultingBuffer
            {
                public ref byte GetPinnableReference()
                {
                    throw new InvalidOperationException();
                }
            }

            private sealed class NoPinnableReference(int capacity)
            {
                public int Capacity => capacity;
            }
            """);
        var project = workspace.Project;
        var options = (CSharpCompilationOptions)project.CompilationOptions!;

        var diagnostics = await HttpWorkspace.AnalyzeAsync(project.WithCompilationOptions(options.WithAllowUnsafe(true)), compilationErrors);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
