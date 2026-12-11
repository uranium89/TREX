namespace Trex.Domain.Engagements;

/// <summary>
/// Raised when work would enter or remain Running without an approved, currently valid
/// authorization. Ambiguous authorization is a stop condition, not a warning.
/// </summary>
public sealed class AuthorizationMissingException : Exception
{
    public AuthorizationMissingException(string message)
        : base(message)
    {
    }
}