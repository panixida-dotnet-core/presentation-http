using System.Text.Json.Nodes;

using Microsoft.OpenApi;

using PANiXiDA.Core.ApiDocumentation.Enumerations;

namespace PANiXiDA.Core.Presentation.Http.Transformers;

internal static class EnumerationOpenApiSchemas
{
    internal static void AddTo(OpenApiDocument document, IReadOnlyList<ApiEnumeration> enumerations)
    {
        foreach (var enumeration in enumerations)
        {
            if (enumeration.Values.Count == 0)
            {
                continue;
            }

            var schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. enumeration.Values.Select(value => JsonValue.Create(value.Name)!)],
                Extensions = new Dictionary<string, IOpenApiExtension>
                {
                    ["x-ms-enum"] = new JsonNodeExtension(new JsonObject
                    {
                        ["name"] = enumeration.Name,
                        ["values"] = new JsonArray([.. enumeration.Values.Select(CreateValue)])
                    })
                }
            };
            if (!document.AddComponent(enumeration.Name, schema))
            {
                throw new InvalidOperationException($"OpenAPI schema '{enumeration.Name}' is already defined.");
            }
        }
    }

    private static JsonObject CreateValue(ApiEnumerationValue value)
    {
        var item = new JsonObject
        {
            ["value"] = value.Name,
            ["name"] = value.Name,
            ["x-id"] = value.Id
        };
        if (value.DisplayName is not null)
        {
            item["description"] = value.DisplayName;
        }

        return item;
    }
}
