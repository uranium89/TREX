using System.Text.Json;

namespace Trex.Application.Agent;

/// <summary>JSON schema sent to models for strict proposal output.</summary>
public static class AgentProposalSchema
{
    public static JsonElement Json { get; } = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            version = new { type = "integer", minimum = 1, maximum = 1 },
            rationale = new { type = "string", minLength = 1, maxLength = 2000 },
            intents = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        kind = new { type = "string", @enum = new[] { "Recon", "Verify", "Report", "WrapUp" } },
                        goal = new { type = "string", minLength = 1, maxLength = 1000 },
                        target = new
                        {
                            type = "object",
                            properties = new
                            {
                                host = new { type = "string", minLength = 1, maxLength = 253 },
                                port = new { type = "integer", minimum = 1, maximum = 65535 }
                            },
                            required = new[] { "host", "port" },
                            additionalProperties = false
                        },
                        action = new
                        {
                            type = "object",
                            properties = new
                            {
                                name = new { type = "string", minLength = 1, maxLength = 200 },
                                @class = new { type = "string", @enum = new[] { "Passive", "ActiveRead", "ActiveIntrusive", "Destructive" } }
                            },
                            required = new[] { "name", "class" },
                            additionalProperties = false
                        },
                        rationale = new { type = "string", minLength = 1, maxLength = 2000 }
                    },
                    required = new[] { "kind", "goal", "rationale" },
                    additionalProperties = false
                }
            },
            toolCalls = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        tool = new { type = "string", minLength = 1, maxLength = 200 },
                        arguments = new { type = "object", properties = new { }, additionalProperties = true }
                    },
                    required = new[] { "tool", "arguments" },
                    additionalProperties = false
                }
            }
        },
        required = new[] { "version", "rationale", "intents" },
        additionalProperties = false
    });
}