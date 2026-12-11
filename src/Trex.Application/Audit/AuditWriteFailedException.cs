namespace Trex.Application.Audit;

/// <summary>
/// Raised when an audit record cannot be persisted. Safety-critical callers must let this
/// fail the operation rather than continuing with an unaudited decision.
/// </summary>
public sealed class AuditWriteFailedException : Exception
{
    public AuditWriteFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}