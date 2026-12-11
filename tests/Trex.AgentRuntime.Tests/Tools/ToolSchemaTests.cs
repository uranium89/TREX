using System.Text.Json;

using Trex.Domain.Tools;

namespace Trex.AgentRuntime.Tests.Tools;

public sealed class ToolSchemaTests
{
    private static readonly string[] RequiredFields = ["host", "port"];
    private static readonly string[] RequiredSingle = ["host"];

    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            host = new { type = "string", minLength = 1, maxLength = 253 },
            port = new { type = "integer", minimum = 1, maximum = 65535 },
            mode = new { type = "string", @enum = new[] { "safe", "read" } }
        },
        required = RequiredFields,
        additionalProperties = false
    });

    [Fact]
    public void Valid_arguments_pass()
    {
        JsonSchemaValidator.ValidateArguments(
            Schema,
            JsonSerializer.SerializeToElement(new { host = "app.lab.example", port = 443, mode = "safe" }));
    }

    [Theory]
    [InlineData("""{ "host":"app.lab.example" }""")]
    [InlineData("""{ "host":"app.lab.example", "port":443, "extra":true }""")]
    [InlineData("""{ "host":"app.lab.example", "port":"443" }""")]
    [InlineData("""{ "host":"app.lab.example", "port":70000 }""")]
    [InlineData("""{ "host":"app.lab.example", "port":443, "mode":"admin" }""")]
    [InlineData("""{ "host":"", "port":443 }""")]
    public void Invalid_arguments_are_rejected(string json)
    {
        Assert.Throws<ToolSchemaException>(
            () => JsonSchemaValidator.ValidateArguments(Schema, JsonDocument.Parse(json).RootElement));
    }

    [Fact]
    public void Unknown_schema_keywords_are_rejected()
    {
        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new { host = new { type = "string", format = "hostname" } },
            required = RequiredSingle
        });

        Assert.Throws<ToolSchemaException>(() => JsonSchemaValidator.EnsureValidSchema(schema));
    }

    [Fact]
    public void Oversized_arguments_and_deep_schemas_are_rejected()
    {
        var huge = JsonSerializer.SerializeToElement(new
        {
            host = new string('a', 20_000),
            port = 443
        });
        Assert.Throws<ToolSchemaException>(() => JsonSchemaValidator.ValidateArguments(Schema, huge));

        var deep = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                a = new
                {
                    type = "object",
                    properties = new
                    {
                        b = new
                        {
                            type = "object",
                            properties = new
                            {
                                c = new
                                {
                                    type = "object",
                                    properties = new
                                    {
                                        d = new
                                        {
                                            type = "object",
                                            properties = new
                                            {
                                                e = new
                                                {
                                                    type = "object",
                                                    properties = new
                                                    {
                                                        f = new
                                                        {
                                                            type = "object",
                                                            properties = new { g = new { type = "string" } }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        });
        Assert.Throws<ToolSchemaException>(() => JsonSchemaValidator.EnsureValidSchema(deep));
    }
}