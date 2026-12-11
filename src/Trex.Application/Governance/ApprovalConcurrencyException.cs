namespace Trex.Application.Governance;

/// <summary>
/// Raised when an approval is decided or consumed concurrently. Callers must not retry an
/// action with the same approval; they must request a new one.
/// </summary>
public sealed class ApprovalConcurrencyException : Exception
{
    public ApprovalConcurrencyException(Guid approvalId, Exception innerException)
        : base($"Approval '{approvalId}' was modified concurrently.", innerException)
    {
        ApprovalId = approvalId;
    }

    public Guid ApprovalId { get; }
}