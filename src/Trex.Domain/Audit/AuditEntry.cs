using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Trex.Domain.Audit;

/// <summary>
/// One immutable, hash-chained audit record. The hash covers every field that affects
/// meaning, including the previous record hash, so modification, deletion, or reordering
/// is detectable.
/// </summary>
public sealed record AuditEntry
{
    private AuditEntry(
        string tenantId,
        long sequence,
        string? engagementId,
        string actorId,
        AuditActorCategory actorCategory,
        string action,
        DateTimeOffset occurredAtUtc,
        string correlationId,
        AuditOutcome outcome,
        string? reason,
        string previousHash,
        string entryHash)
    {
        TenantId = tenantId;
        Sequence = sequence;
        EngagementId = engagementId;
        ActorId = actorId;
        ActorCategory = actorCategory;
        Action = action;
        OccurredAtUtc = occurredAtUtc;
        CorrelationId = correlationId;
        Outcome = outcome;
        Reason = reason;
        PreviousHash = previousHash;
        EntryHash = entryHash;
    }

    public string TenantId { get; }

    public long Sequence { get; }

    public string? EngagementId { get; }

    public string ActorId { get; }

    public AuditActorCategory ActorCategory { get; }

    public string Action { get; }

    public DateTimeOffset OccurredAtUtc { get; }

    public string CorrelationId { get; }

    public AuditOutcome Outcome { get; }

    public string? Reason { get; }

    public string PreviousHash { get; }

    public string EntryHash { get; }

    /// <summary>
    /// Rehydrates a stored entry exactly as persisted. Callers must run
    /// <see cref="AuditHashChain.Verify"/> before trusting it.
    /// </summary>
    public static AuditEntry Rehydrate(
        string tenantId,
        long sequence,
        string? engagementId,
        string actorId,
        AuditActorCategory actorCategory,
        string action,
        DateTimeOffset occurredAtUtc,
        string correlationId,
        AuditOutcome outcome,
        string? reason,
        string previousHash,
        string entryHash) =>
        new(
            tenantId,
            sequence,
            engagementId,
            actorId,
            actorCategory,
            action,
            occurredAtUtc,
            correlationId,
            outcome,
            reason,
            previousHash,
            entryHash);

    /// <summary>Creates the next entry in a chain and computes its hash.</summary>
    public static AuditEntry Create(
        string tenantId,
        long sequence,
        string? engagementId,
        string actorId,
        AuditActorCategory actorCategory,
        string action,
        DateTimeOffset occurredAtUtc,
        string correlationId,
        AuditOutcome outcome,
        string? reason,
        string previousHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(previousHash);
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        occurredAtUtc = AuditHashChain.NormalizeTimestamp(occurredAtUtc);

        var hash = AuditHashChain.ComputeHash(
            tenantId,
            sequence,
            engagementId,
            actorId,
            actorCategory,
            action,
            occurredAtUtc,
            correlationId,
            outcome,
            reason,
            previousHash);

        return new AuditEntry(
            tenantId,
            sequence,
            engagementId,
            actorId,
            actorCategory,
            action,
            occurredAtUtc.ToUniversalTime(),
            correlationId,
            outcome,
            reason,
            previousHash,
            hash);
    }
}

/// <summary>Deterministic SHA-256 hash chain over audit entries.</summary>
public static class AuditHashChain
{
    public const string GenesisHash = "GENESIS";

    public static string ComputeHash(
        string tenantId,
        long sequence,
        string? engagementId,
        string actorId,
        AuditActorCategory actorCategory,
        string action,
        DateTimeOffset occurredAtUtc,
        string correlationId,
        AuditOutcome outcome,
        string? reason,
        string previousHash)
    {
        var builder = new StringBuilder();
        Append(builder, tenantId);
        Append(builder, sequence.ToString(CultureInfo.InvariantCulture));
        Append(builder, engagementId);
        Append(builder, actorId);
        Append(builder, actorCategory.ToString());
        Append(builder, action);
        Append(
            builder,
            NormalizeTimestamp(occurredAtUtc).ToString("O", CultureInfo.InvariantCulture));
        Append(builder, correlationId);
        Append(builder, outcome.ToString());
        Append(builder, reason);
        Append(builder, previousHash);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    /// <summary>
    /// Verifies sequence continuity, tenant consistency, previous-hash links, and every
    /// recomputed hash. Entries must be supplied in sequence order.
    /// </summary>
    public static AuditVerificationResult Verify(IReadOnlyList<AuditEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (entries.Count == 0)
        {
            return AuditVerificationResult.Valid(0);
        }

        var tenantId = entries[0].TenantId;
        var previousHash = GenesisHash;
        long expectedSequence = 1;

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];

            if (!string.Equals(entry.TenantId, tenantId, StringComparison.Ordinal))
            {
                return AuditVerificationResult.Invalid(entry.Sequence, "Audit chain mixes tenants.");
            }

            if (entry.Sequence != expectedSequence)
            {
                return AuditVerificationResult.Invalid(
                    entry.Sequence,
                    $"Expected sequence {expectedSequence} but found {entry.Sequence}; entries were deleted or reordered.");
            }

            if (!string.Equals(entry.PreviousHash, previousHash, StringComparison.Ordinal))
            {
                return AuditVerificationResult.Invalid(
                    entry.Sequence,
                    "Previous-hash link does not match the preceding entry.");
            }

            var expectedHash = ComputeHash(
                entry.TenantId,
                entry.Sequence,
                entry.EngagementId,
                entry.ActorId,
                entry.ActorCategory,
                entry.Action,
                entry.OccurredAtUtc,
                entry.CorrelationId,
                entry.Outcome,
                entry.Reason,
                entry.PreviousHash);

            if (!string.Equals(entry.EntryHash, expectedHash, StringComparison.Ordinal))
            {
                return AuditVerificationResult.Invalid(
                    entry.Sequence,
                    "Entry hash does not match its content.");
            }

            previousHash = entry.EntryHash;
            expectedSequence++;
        }

        return AuditVerificationResult.Valid(entries.Count);
    }

    /// <summary>
    /// PostgreSQL timestamptz stores microseconds. Normalize before hashing so a value read
    /// back from the database produces the same hash as the value that was written.
    /// </summary>
    public static DateTimeOffset NormalizeTimestamp(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        var microseconds = utc.Ticks - (utc.Ticks % 10);
        return new DateTimeOffset(microseconds, TimeSpan.Zero);
    }

    private static void Append(StringBuilder builder, string? value)
    {
        var text = value ?? string.Empty;
        builder.Append(text.Length.ToString(CultureInfo.InvariantCulture));
        builder.Append(':');
        builder.Append(text);
        builder.Append('\n');
    }
}