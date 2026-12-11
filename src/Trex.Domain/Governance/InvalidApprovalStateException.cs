namespace Trex.Domain.Governance;

/// <summary>Raised when an approval action is invalid for its current state.</summary>
public sealed class InvalidApprovalStateException : Exception
{
    public InvalidApprovalStateException(ApprovalStatus status, string operation, string detail)
        : base($"Cannot {operation} an approval in state '{status}': {detail}")
    {
        Status = status;
        Operation = operation;
    }

    public ApprovalStatus Status { get; }

    public string Operation { get; }
}