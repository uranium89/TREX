namespace Trex.Infrastructure.Llm;

/// <summary>Configuration for provider adapters. Secrets come from environment or a secret store.</summary>
public sealed class LlmOptions
{
    public Dictionary<string, LlmProviderOptions> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Trex.Application.Llm.LlmProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string DefaultProfile { get; set; } = "default";
}

public sealed class LlmProviderOptions
{
    /// <summary>openai, azure-openai, openai-compatible, ollama, or anthropic.</summary>
    public string Type { get; set; } = "openai-compatible";

    public string? BaseAddress { get; set; }

    public string? ApiKey { get; set; }

    public string? Model { get; set; }

    public string? ApiVersion { get; set; }

    public string? Deployment { get; set; }

    public int TimeoutSeconds { get; set; } = 100;
}