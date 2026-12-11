using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;

namespace Trex.Infrastructure.Tests.Evidence;

public sealed class EvidenceAccessServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private static readonly Guid EvidenceId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 19, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Analyst = new("analyst-1", AuditActorCategory.Human);
    private const string Sha = "abcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcd";

    [Fact]
    public async Task Redacted_access_is_allowed_and_audited()
    {
        var harness = new Harness();

        var content = await harness.Service.ReadAsync(
            "tenant-a", EngagementId, EvidenceId, EvidenceDirection.Response,
            EvidenceAccessLevel.Redacted, Analyst, "corr");

        Assert.Equal(EvidenceId, content.EvidenceId);
        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "evidence.accessed" && entry.Outcome == AuditOutcome.Allowed);
    }

    [Fact]
    public async Task Raw_access_is_denied_without_explicit_permission_and_audited()
    {
        var harness = new Harness();

        await Assert.ThrowsAsync<EvidenceAccessDeniedException>(
            () => harness.Service.ReadAsync(
                "tenant-a", EngagementId, EvidenceId, EvidenceDirection.Response,
                EvidenceAccessLevel.Raw, Analyst, "corr"));

        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "evidence.access.denied" && entry.Outcome == AuditOutcome.Denied);
    }

    [Fact]
    public async Task Raw_access_is_allowed_for_an_explicitly_configured_actor()
    {
        var harness = new Harness(rawActors: ["senior-reviewer"]);

        var content = await harness.Service.ReadAsync(
            "tenant-a", EngagementId, EvidenceId, EvidenceDirection.Response,
            EvidenceAccessLevel.Raw, new ActorContext("senior-reviewer", AuditActorCategory.Human),
            "corr");

        Assert.Equal(EvidenceId, content.EvidenceId);
        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "evidence.accessed"
            && entry.Reason!.Contains("level Raw", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_missing_or_tampered_record_is_audited_and_rethrown()
    {
        var harness = new Harness();
        harness.Reader.Fail = true;

        await Assert.ThrowsAsync<EvidenceReadException>(
            () => harness.Service.ReadAsync(
                "tenant-a", EngagementId, EvidenceId, EvidenceDirection.Response,
                EvidenceAccessLevel.Redacted, Analyst, "corr"));

        Assert.Contains(harness.Audit.Entries, entry =>
            entry.Action == "evidence.access.denied" && entry.Outcome == AuditOutcome.Denied);
    }

    [Fact]
    public async Task Audit_reasons_do_not_include_evidence_content()
    {
        var harness = new Harness();

        _ = await harness.Service.ReadAsync(
            "tenant-a", EngagementId, EvidenceId, EvidenceDirection.Response,
            EvidenceAccessLevel.Redacted, Analyst, "corr");

        Assert.DoesNotContain(harness.Audit.Entries, entry =>
            entry.Reason?.Contains("sensitive response body", StringComparison.Ordinal) == true);
    }

    private sealed class Harness
    {
        public Harness(params string[] rawActors)
        {
            Reader = new StubReader();
            Audit = new CapturingAuditLog();
            var clock = new FixedClock();
            Service = new EvidenceAccessService(
                Reader,
                new ConfiguredEvidenceAccessPolicy(new EvidenceAccessOptions
                {
                    RawAccessActorIds = new HashSet<string>(rawActors, StringComparer.Ordinal)
                }),
                new AuditService(Audit, clock),
                clock);
        }

        public StubReader Reader { get; }

        public CapturingAuditLog Audit { get; }

        public EvidenceAccessService Service { get; }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class StubReader : IEvidenceReader
    {
        public bool Fail { get; set; }

        public Task<EvidenceContent> ReadAsync(
            string tenantId,
            Guid engagementId,
            Guid evidenceId,
            EvidenceDirection direction,
            CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new EvidenceReadException("Evidence hash does not match.");
            }

            return Task.FromResult(new EvidenceContent(
                evidenceId,
                engagementId,
                direction,
                "sensitive response body",
                Sha,
                22,
                EvidenceCaptureStatus.Redacted));
        }
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft,
            CancellationToken cancellationToken = default)
        {
            var entry = AuditEntry.Rehydrate(
                draft.TenantId,
                Entries.Count + 1,
                draft.EngagementId,
                draft.ActorId,
                draft.ActorCategory,
                draft.Action,
                draft.OccurredAtUtc,
                draft.CorrelationId,
                draft.Outcome,
                draft.Reason,
                new string('0', 64),
                new string('1', 64));
            Entries.Add(entry);
            return Task.FromResult(entry);
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId,
            string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(
                Entries.Where(entry => entry.TenantId == tenantId).ToArray());

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}