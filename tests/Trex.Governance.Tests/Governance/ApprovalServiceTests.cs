using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class ApprovalServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly ActorContext Requester = new("human-1", AuditActorCategory.Human);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);

    [Fact]
    public async Task Request_creates_a_pending_approval_and_audits()
    {
        var harness = CreateService();

        var approval = await harness.Service.CreateAsync(
            "tenant-a",
            EngagementId,
            "http.post",
            ActionClass.ActiveRead,
            "app.lab.example",
            443,
            "Verify the form handler.",
            Requester,
            Now.AddMinutes(30),
            "corr");

        Assert.Equal(ApprovalStatus.Pending, approval.Status);
        Assert.Equal("human-1", approval.RequestedBy);
        var entry = Assert.Single(harness.Audit.Entries);
        Assert.Equal("approval.requested", entry.Action);
        Assert.Equal(AuditOutcome.ApprovalRequired, entry.Outcome);
    }

    [Fact]
    public async Task Non_human_cannot_request_approval()
    {
        var harness = CreateService();
        var model = new ActorContext("model-1", AuditActorCategory.Model);

        await Assert.ThrowsAsync<ArgumentException>(
            () => harness.Service.CreateAsync(
                "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
                "app.lab.example", 443, "reason", model, Now.AddMinutes(30), "corr"));
    }

    [Fact]
    public async Task Another_human_can_approve_but_self_approval_is_rejected()
    {
        var harness = CreateService();
        var approval = await RequestAsync(harness);

        var approved = await harness.Service.ApproveAsync(
            "tenant-a", approval.Id, Reviewer, "ok", "corr-approve");

        Assert.Equal(ApprovalStatus.Approved, approved.Status);
        Assert.Equal("reviewer-1", approved.DecidedBy);
        Assert.Equal("approval.approved", harness.Audit.Entries[^1].Action);

        var second = await RequestAsync(harness);
        await Assert.ThrowsAsync<SelfApprovalException>(
            () => harness.Service.ApproveAsync(
                "tenant-a", second.Id, Requester, "self", "corr-self"));
    }

    [Fact]
    public async Task Deny_records_the_decision()
    {
        var harness = CreateService();
        var approval = await RequestAsync(harness);

        var denied = await harness.Service.DenyAsync(
            "tenant-a", approval.Id, Reviewer, "not justified", "corr-deny");

        Assert.Equal(ApprovalStatus.Denied, denied.Status);
        Assert.Equal("approval.denied", harness.Audit.Entries[^1].Action);
        Assert.Equal(AuditOutcome.Denied, harness.Audit.Entries[^1].Outcome);
    }

    [Fact]
    public async Task Excessive_lifetime_is_rejected()
    {
        var harness = CreateService();

        await Assert.ThrowsAsync<ArgumentException>(
            () => harness.Service.CreateAsync(
                "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
                "app.lab.example", 443, "reason", Requester, Now.AddDays(2), "corr"));
    }

    [Fact]
    public async Task Pending_requests_are_listed_per_engagement()
    {
        var harness = CreateService();
        await RequestAsync(harness);

        var pending = await harness.Service.ListPendingAsync("tenant-a", EngagementId);

        Assert.Single(pending);
        Assert.Empty(await harness.Service.ListPendingAsync("tenant-b", EngagementId));
    }

    private static async Task<ApprovalRequest> RequestAsync(Harness harness) =>
        await harness.Service.CreateAsync(
            "tenant-a",
            EngagementId,
            "http.post",
            ActionClass.ActiveRead,
            "app.lab.example",
            443,
            "Verify the form handler.",
            Requester,
            Now.AddMinutes(30),
            "corr-request");

    private static Harness CreateService()
    {
        var repository = new FakeApprovalRepository();
        var audit = new CapturingAuditLog();
        var service = new ApprovalService(
            repository,
            new AuditService(audit, new FixedClock()),
            new FixedClock());
        return new Harness(service, audit);
    }

    private sealed record Harness(ApprovalService Service, CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeApprovalRepository : IApprovalRepository
    {
        private readonly Dictionary<Guid, ApprovalRequest> _items = [];

        public Task<ApprovalRequest?> FindAsync(
            string tenantId, Guid approvalId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue(approvalId, out var approval)
                && approval.TenantId == tenantId
                ? Clone(approval)
                : null);

        public Task<IReadOnlyList<ApprovalRequest>> ListPendingAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>(
                _items.Values
                    .Where(item => item.TenantId == tenantId
                        && item.EngagementId == engagementId
                        && item.Status == ApprovalStatus.Pending)
                    .Select(Clone)
                    .ToArray());

        public Task<int> CountPendingAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Values.Count(item => item.TenantId == tenantId
                && item.Status == ApprovalStatus.Pending));

        public Task<ApprovalRequest?> FindApprovedForActionAsync(
            string tenantId,
            Guid engagementId,
            string actionName,
            ActionClass actionClass,
            string targetHost,
            int targetPort,
            DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ApprovalRequest?>(null);

        public Task AddAsync(ApprovalRequest approval, CancellationToken cancellationToken = default)
        {
            _items[approval.Id] = Clone(approval);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            ApprovalRequest approval, long expectedRevision, CancellationToken cancellationToken = default)
        {
            if (!_items.TryGetValue(approval.Id, out var stored)
                || stored.Revision != expectedRevision)
            {
                throw new ApprovalConcurrencyException(
                    approval.Id,
                    new InvalidOperationException("revision mismatch"));
            }

            _items[approval.Id] = Clone(approval);
            return Task.CompletedTask;
        }

        private static ApprovalRequest Clone(ApprovalRequest approval) => ApprovalRequest.Rehydrate(
            approval.TenantId,
            approval.Id,
            approval.EngagementId,
            approval.ActionName,
            approval.ActionClass,
            approval.TargetHost,
            approval.TargetPort,
            approval.RequestedBy,
            approval.RequestReason,
            approval.RequestedAtUtc,
            approval.ExpiresAtUtc,
            approval.Status,
            approval.DecidedBy,
            approval.DecidedAtUtc,
            approval.DecisionReason,
            approval.ConsumedAtUtc,
            approval.Revision);
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            Entries.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId,
                Entries.Count,
                draft.EngagementId,
                draft.ActorId,
                draft.ActorCategory,
                draft.Action,
                draft.OccurredAtUtc,
                draft.CorrelationId,
                draft.Outcome,
                draft.Reason,
                AuditHashChain.GenesisHash));
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}