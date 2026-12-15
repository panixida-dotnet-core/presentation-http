using PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Presentation.Http.Shared.Architecture;

namespace PANiXiDA.Core.Presentation.Http.Analyzers.UnitTests;

public sealed partial class HttpRegistrationTests
{
    [Theory(DisplayName = "A mapping helper only checks registrations in operands that may run")]
    [InlineData("false", "_ = enabled && Record(builder);", false)]
    [InlineData("true", "_ = enabled && Record(builder);", true)]
    [InlineData("true", "_ = enabled || Record(builder);", false)]
    [InlineData("false", "_ = enabled || Record(builder);", true)]
    [InlineData("Enabled", "_ = enabled && Record(builder);", true)]
    [InlineData("false", "_ = enabled & Record(builder);", true)]
    [InlineData("true", "_ = enabled | Record(builder);", true)]
    [InlineData("true", "_ = Record(builder) || enabled;", true)]
    [InlineData("false", "if (enabled && Enabled) Record(builder);", false)]
    [InlineData("true", "if (!(enabled || Enabled)) Record(builder);", false)]
    [InlineData("true", "if (enabled && Enabled) Record(builder);", true)]
    [InlineData("true", "if (enabled || Enabled) Record(builder);", true)]
    [InlineData("false", "_ = true switch { true when enabled && Record(builder) => Record(builder), _ => false };", false)]
    [InlineData("false", "_ = new RuntimeChoice() && RecordChoice(builder);", true)]
    public async Task BoundMappingOperands(string argument, string expression, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static bool Enabled => Environment.TickCount > 0;
            private static void Register(EndpointMapBuilder builder, bool enabled)
            {
                {{expression}}
            }

            private static bool Record(EndpointMapBuilder builder)
            {
                ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent);
                return Enabled;
            }

            private static RuntimeChoice RecordChoice(EndpointMapBuilder builder)
            {
                Record(builder);
                return new();
            }

            private sealed class RuntimeChoice
            {
                public static RuntimeChoice operator &(RuntimeChoice left, RuntimeChoice right) => right;
                public static bool operator true(RuntimeChoice value) => Enabled;
                public static bool operator false(RuntimeChoice value) => !Enabled;
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }

    [Theory(DisplayName = "A mapping helper checks coalescing and conditional access operands when they can run")]
    [InlineData("\"name\"", "_ = name ?? Record(builder);", false)]
    [InlineData("null", "_ = name ?? Record(builder);", true)]
    [InlineData("RuntimeName", "_ = name ?? Record(builder);", true)]
    [InlineData("\"name\"", "_ = name?.StartsWith(Record(builder));", true)]
    [InlineData("null", "_ = name?.StartsWith(Record(builder));", false)]
    [InlineData("RuntimeName", "_ = name?.StartsWith(Record(builder));", true)]
    public async Task BoundNullableMappingOperands(string argument, string expression, bool missing)
    {
        using var workspace = new HttpWorkspace();
        workspace.AddGroup(IntentGroupMapping);
        workspace.AddEndpoint("ListEndpoint", $$"""
            public void Map(EndpointMapBuilder builder) => Register(builder, {{argument}});

            private static string? RuntimeName => Environment.TickCount > 0 ? "name" : null;

            private static void Register(EndpointMapBuilder builder, string? name)
            {
                {{expression}}
            }

            private static string Record(EndpointMapBuilder builder)
            {
                ((IEndpointRouteBuilder)builder).MapGet(builder.Route, TypedResults.NoContent);
                return "name";
            }
            """);

        var diagnostics = await HttpWorkspace.AnalyzeAsync(workspace.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(missing ? [HttpDiagnosticIds.Authorization] : []);
    }
}
