namespace Trex.Application.Scope;

/// <summary>Raised when a hostname cannot be resolved. Scope evaluation treats this as deny.</summary>
public sealed class ScopeResolutionException : Exception
{
    public ScopeResolutionException(string host, Exception innerException)
        : base($"Could not resolve target host '{host}'.", innerException)
    {
        Host = host;
    }

    public string Host { get; }
}