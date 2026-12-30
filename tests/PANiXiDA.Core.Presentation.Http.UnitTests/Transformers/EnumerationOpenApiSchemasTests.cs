using Microsoft.OpenApi;

using PANiXiDA.Core.ApiDocumentation.Enumerations;
using PANiXiDA.Core.Presentation.Http.Transformers;

namespace PANiXiDA.Core.Presentation.Http.UnitTests.Transformers;

public sealed class EnumerationOpenApiSchemasTests
{
    [Fact(DisplayName = "An enumeration cannot replace a payload schema with the same name")]
    public void AddTo_ShouldRejectExistingSchema()
    {
        var document = new OpenApiDocument();
        var payload = new OpenApiSchema { Type = JsonSchemaType.Object };
        document.AddComponent("Status", payload);
        var status = new ApiEnumeration("Status", [new(1, "Ready")]);

        var error = Should.Throw<InvalidOperationException>(() => EnumerationOpenApiSchemas.AddTo(document, [status]));

        error.Message.ShouldContain("Status");
        document.Components!.Schemas!["Status"].ShouldBeSameAs(payload);
    }
}
