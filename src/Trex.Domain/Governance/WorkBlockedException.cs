namespace Trex.Domain.Governance;

/// <summary>
/// Raised when work may not start because a stop is active or authorization is missing,
/// expired, or otherwise invalid. Callers must not retry without a fresh check.
/// </summary>
public sealed class WorkBlockedException : Exception
{
    public WorkBlockedException(string message)
        : base(message)
    {
    }
}