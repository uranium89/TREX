namespace Trex.Domain.Audit;

/// <summary>Result of verifying an audit chain.</summary>
public sealed record AuditVerificationResult
{
    private AuditVerificationResult(bool isValid, long verifiedCount, long? invalidSequence, string? reason)
    {
        IsValid = isValid;
        VerifiedCount = verifiedCount;
        InvalidSequence = invalidSequence;
        Reason = reason;
    }

    public bool IsValid { get; }

    public long VerifiedCount { get; }

    public long? InvalidSequence { get; }

    public string? Reason { get; }

    public static AuditVerificationResult Valid(long verifiedCount) =>
        new(true, verifiedCount, null, null);

    public static AuditVerificationResult Invalid(long sequence, string reason) =>
        new(false, sequence - 1, sequence, reason);
}