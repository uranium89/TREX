namespace Trex.Infrastructure.Llm;

/// <summary>
/// Configuration for the Pi harness bridge. Disabled by default: no outbound call is made and
/// Pi profiles fail closed until an operator opts in with <c>PiBridge:Enabled=true</c>.
/// </summary>
public sealed class PiBridgeOptions
{
    public bool Enabled { get; set; }

    public string BaseUrl { get; set; } = "http://127.0.0.1:8090";

    /// <summary>Bearer token for the bridge. Never logged or returned by an endpoint.</summary>
    public string AuthToken { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 60;

    public int MaxTurnsPerCycle { get; set; } = 40;
}