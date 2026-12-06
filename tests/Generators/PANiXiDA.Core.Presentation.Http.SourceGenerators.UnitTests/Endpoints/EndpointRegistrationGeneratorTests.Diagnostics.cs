namespace PANiXiDA.Core.Presentation.Http.SourceGenerators.UnitTests.Endpoints;

public sealed partial class EndpointRegistrationGeneratorTests
{
    [Theory(DisplayName = "Endpoint generator diagnoses unsupported group types and constructors")]
    [InlineData("private class Group : Base { }", "public class Container {", "}", "PANHTTPSG001")]
    [InlineData("file class Group : Base { }", "", "", "PANHTTPSG001")]
    [InlineData("public class Group<T> : Base { }", "", "", "PANHTTPSG001")]
    [InlineData("public class Group : Base { private Group() { } }", "", "", "PANHTTPSG002")]
    [InlineData("public class Group : Base { public Group() { } public Group(string value) { } }", "", "", "PANHTTPSG002")]
    [InlineData("public class Group : Base { public Group(ref int value) { } }", "", "", "PANHTTPSG003")]
    [InlineData("public class Group : Base { public Group(System.Span<int> value) { } }", "", "", "PANHTTPSG003")]
    [InlineData("public unsafe class Group : Base { public Group(int* value) { } }", "", "", "PANHTTPSG003")]
    [InlineData("public unsafe class Group : Base { public Group(delegate*<void> value) { } }", "", "", "PANHTTPSG003")]
    [InlineData("public class Group : Base { public required string Value { get; init; } }", "", "", "PANHTTPSG003")]
    [InlineData("public class Group : Base { public Group([Microsoft.Extensions.DependencyInjection.ServiceKey] object key) { } }", "", "", "PANHTTPSG003")]
    [InlineData("public class Group : Base { public Group([Microsoft.Extensions.DependencyInjection.FromKeyedServices] object value) { } }", "", "", "PANHTTPSG003")]
    [InlineData("public class Group : Base { public Group([Microsoft.Extensions.DependencyInjection.FromKeyedServices(new int[] { 1 })] object value) { } }", "", "", "PANHTTPSG003")]
    [InlineData("public class Group : Base { [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor] public Group() { } [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor] public Group(string value) { } }", "", "", "PANHTTPSG002")]
    public void Generate_ShouldDiagnoseUnsupportedTypes(
        string declaration,
        string prefix,
        string suffix,
        string diagnostic)
    {
        var source = GroupBaseSource + prefix + declaration + suffix;

        var (result, _) = Compile(source, diagnostic);

        result.Diagnostics.Single().Id.ShouldBe(diagnostic);
    }

    [Fact(DisplayName = "Endpoint generator rejects ref-like groups without generating invalid generic registrations")]
    public void Generate_ShouldRejectRefLikeGroup()
    {
        const string source = """
            public ref struct Group : PANiXiDA.Core.Presentation.Http.Endpoints.IEndpointGroup
            {
                public string Route => "/";
                public string Name => "Group";
                public Asp.Versioning.ApiVersion ApiVersion => new(1, 0);
                public void Map(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints) { }
            }
            """;

        var (result, _) = Compile(source, "PANHTTPSG001");

        result.GeneratedTrees
            .Single()
            .GetText(TestContext.Current.CancellationToken)
            .ToString()
            .ShouldNotContain("typeof(global::Group)");
    }

    [Theory(DisplayName = "Endpoint generator diagnoses incomplete constructor code without crashing during editing")]
    [InlineData("public Group([Microsoft.Extensions.DependencyInjection.FromKeyedServices(Unknown)] object value) { }", "CS0103")]
    [InlineData("private class Dependency { } public Group(Dependency value) { }", "CS0051")]
    public void Generate_ShouldHandleInvalidConstructorSource(
        string members,
        string compilerDiagnostic)
    {
        var source = GroupBaseSource + "public class Group : Base { " + members + " }";

        var (result, _) = Compile(source, "PANHTTPSG003", expectedCompilerDiagnostic: compilerDiagnostic);

        result.Results.Single().Exception.ShouldBeNull();
    }

    [Fact(DisplayName = "Endpoint generator rejects endpoints targeting a group from another assembly")]
    public void Generate_ShouldRejectExternalGroup()
    {
        const string source = """
            public class Endpoint : PANiXiDA.Core.Presentation.Http.Endpoints.IEndpoint<OtherEndpointGroup>
            {
                public string Route => "/";
                public string Name => "External";
                public string Summary => "External group.";
                public void Map(PANiXiDA.Core.Presentation.Http.Endpoints.EndpointMapBuilder builder) { }
            }
            """;
        var (_, external) = Compile(GroupBaseSource + "public class OtherEndpointGroup : Base { }");

        var (result, _) = Compile(source, "PANHTTPSG004", additionalReference: external.ToMetadataReference());

        result.Diagnostics
            .Single()
            .GetMessage()
            .ShouldContain("must be declared in the same assembly");
    }
}
