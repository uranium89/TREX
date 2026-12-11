using Trex.Domain.Audit;

namespace Trex.Governance.Tests.Audit;

public sealed class AuditHashChainTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Empty_chain_is_valid()
    {
        var result = AuditHashChain.Verify([]);

        Assert.True(result.IsValid);
        Assert.Equal(0, result.VerifiedCount);
    }

    [Fact]
    public void Created_chain_verifies_and_links_hashes()
    {
        var entries = BuildChain(5);

        var result = AuditHashChain.Verify(entries);

        Assert.True(result.IsValid, result.Reason);
        Assert.Equal(5, result.VerifiedCount);
        Assert.Equal(AuditHashChain.GenesisHash, entries[0].PreviousHash);
        Assert.Equal(entries[0].EntryHash, entries[1].PreviousHash);
        Assert.NotEqual(entries[0].EntryHash, entries[1].EntryHash);
    }

    [Fact]
    public void Modified_content_is_detected()
    {
        var entries = BuildChain(4);
        var tampered = entries.ToArray();
        tampered[2] = AuditEntry.Rehydrate(
            tampered[2].TenantId,
            tampered[2].Sequence,
            tampered[2].EngagementId,
            tampered[2].ActorId,
            tampered[2].ActorCategory,
            "tampered-action",
            tampered[2].OccurredAtUtc,
            tampered[2].CorrelationId,
            tampered[2].Outcome,
            tampered[2].Reason,
            tampered[2].PreviousHash,
            tampered[2].EntryHash);

        var result = AuditHashChain.Verify(tampered);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.InvalidSequence);
    }

    [Fact]
    public void Deleted_entry_is_detected_as_sequence_gap()
    {
        var entries = BuildChain(4).ToList();
        entries.RemoveAt(1);

        var result = AuditHashChain.Verify(entries);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.InvalidSequence);
        Assert.Contains("deleted or reordered", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Reordered_entries_are_detected()
    {
        var entries = BuildChain(3).ToList();
        (entries[1], entries[2]) = (entries[2], entries[1]);

        var result = AuditHashChain.Verify(entries);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.InvalidSequence);
    }

    [Fact]
    public void Mixed_tenants_are_rejected()
    {
        var entries = BuildChain(2).ToList();
        var second = entries[1];
        entries[1] = AuditEntry.Create(
            "other-tenant",
            second.Sequence,
            second.EngagementId,
            second.ActorId,
            second.ActorCategory,
            second.Action,
            second.OccurredAtUtc,
            second.CorrelationId,
            second.Outcome,
            second.Reason,
            second.PreviousHash);

        var result = AuditHashChain.Verify(entries);

        Assert.False(result.IsValid);
        Assert.Contains("mixes tenants", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Hash_is_deterministic_across_calls()
    {
        var first = AuditEntry.Create(
            "tenant-a", 1, "eng-1", "actor", AuditActorCategory.Human, "action",
            BaseTime, "corr", AuditOutcome.Allowed, "reason", AuditHashChain.GenesisHash);
        var second = AuditEntry.Create(
            "tenant-a", 1, "eng-1", "actor", AuditActorCategory.Human, "action",
            BaseTime, "corr", AuditOutcome.Allowed, "reason", AuditHashChain.GenesisHash);

        Assert.Equal(first.EntryHash, second.EntryHash);
    }

    private static List<AuditEntry> BuildChain(int count)
    {
        var entries = new List<AuditEntry>(count);
        var previousHash = AuditHashChain.GenesisHash;

        for (var index = 1; index <= count; index++)
        {
            var entry = AuditEntry.Create(
                "tenant-a",
                index,
                "eng-1",
                "actor-1",
                index % 2 == 0 ? AuditActorCategory.Rule : AuditActorCategory.Human,
                $"action-{index}",
                BaseTime.AddMinutes(index),
                $"corr-{index}",
                AuditOutcome.Recorded,
                $"reason-{index}",
                previousHash);

            entries.Add(entry);
            previousHash = entry.EntryHash;
        }

        return entries;
    }
}