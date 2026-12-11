namespace Trex.Domain.Governance;

/// <summary>Raised when an RoE version is approved or superseded from an invalid state.</summary>
public sealed class InvalidRoeStateException : Exception
{
    public InvalidRoeStateException(RoeStatus status, string operation)
        : base($"Cannot {operation} a Rules of Engagement version in state '{status}'.")
    {
        Status = status;
        Operation = operation;
    }

    public RoeStatus Status { get; }

    public string Operation { get; }
}