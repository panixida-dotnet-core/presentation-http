using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    private static async Task AssertListAccessAuthorization(string usePattern, string length, string members, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder)
            {
                try
                {
                    var route = builder.MapGet(builder.Route, TypedResults.NoContent);
                    Authorize(route, enabled: false);
                }
                catch (InvalidOperationException) { }
            }

            private static void Authorize(RouteHandlerBuilder route, bool enabled)
            {
                {{usePattern}}
                route.RequireAuthorization();
            }

            private sealed class Validator
            {
                public int Length => {{length}};
                public int Count => 1;
                public bool IsValid => true;
                public int Priority => 1;
                public readonly int Flags = 1;
                {{members}}
            }

            private class CountedView
            {
                public int Count => 1;

                public void Deconstruct(out int first, out int second)
                {
                    first = Count;
                    second = Count;
                }
            }

            private sealed class LengthOnlyView
            {
                public int Length => 1;
            }

            private class CountedListView : CountedView
            {
                public int this[int index] => index;
            }

            private sealed class LongLengthView : CountedListView
            {
                public long Length => 1;
            }

            private sealed class StaticLengthView : CountedListView
            {
                public static int Length => 1;
            }

            private sealed class WriteOnlyLengthView : CountedListView
            {
                public int Length { set { } }
            }

            private sealed class IndexView : CountedView
            {
                public int this[Index index] => 0;
            }

            private sealed class StringIndexerView : CountedView
            {
                public int this[string index] => 0;
            }

            private sealed class MultiIndexerView : CountedView
            {
                public int this[int index, int other] => index + other;
            }

            private sealed class WriteOnlyIndexerView : CountedView
            {
                public int this[int index] { set { } }
            }

            private interface ICountedSlice
            {
                int Count { get; }
            }

            private interface IReadableSlice
            {
                int this[int index] { get; }
            }

            private interface IIndexedCountedSlice : ICountedSlice, IReadableSlice;
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
