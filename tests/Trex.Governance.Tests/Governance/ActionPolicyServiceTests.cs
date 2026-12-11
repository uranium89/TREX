using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class ActionPolicyServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);

    [Fact]
    public async Task Configure_creates_then_updates_the_policy_with_audit()
    {
        var harness = CreateService();

        var first = await harness.Service.ConfigureAsync(
            "tenant-a", EngagementId, Modes(ApprovalMode.RequireApproval), Actor, "corr-1");
        var second = await harness.Service.ConfigureAsync(
            "tenant-a", EngagementId, Modes(ApprovalMode.Forbid), Actor, "corr-2");

        Assert.Equal(1, first.Version);
        Assert.Equal(2, second.Version);
        Assert.Equal(ApprovalMode.Forbid, second.ModeFor(ActionClass.ActiveRead));
        Assert.Equal(2, harness.Audit.Entries.Count);
        Assert.Equal("action.policy.created", harness.Audit.Entries[0].Action);
        Assert.Equal("action.policy.updated", harness.Audit.Entries[1].Action);
    }

    [Fact]
    public async Task Audit_failure_blocks_policy_creation()
    {
        var repository = new FakeActionPolicyRepository();
        var service = new ActionPolicyService(
            repository,
            new AuditService(new ThrowingAuditLog(), new FixedClock()),
            new FixedClock());

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => service.ConfigureAsync("tenant-a", EngagementId, Modes(ApprovalMode.AutoAllow), Actor, "corr"));

        Assert.Null(await repository.FindAsync("tenant-a", EngagementId));
    }

    private static Harness CreateService()
    {
        var repository = new FakeActionPolicyRepository();
        var audit = new CapturingAuditLog();
        var service = new ActionPolicyService(
            repository,
            new AuditService(audit, new FixedClock()),
            new FixedClock());
        return new Harness(service, audit);
    }

    private static Dictionary<ActionClass, ApprovalMode> Modes(ApprovalMode activeRead) => new()
    {
        [ActionClass.Passive] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveRead] = activeRead,
        [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
        [ActionClass.Destructive] = ApprovalMode.RequireApproval
    };

    private sealed record Harness(ActionPolicyService Service, CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeActionPolicyRepository : IActionPolicyRepository
    {
        private ActionPolicy? _policy;

        public Task<ActionPolicy?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_policy is not null
                && _policy.TenantId == tenantId
                && _policy.EngagementId == engagementId
                ? _policy
                : null);

        public Task AddAsync(ActionPolicy policy, CancellationToken cancellationToken = default)
        {
            _policy = policy;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            ActionPolicy policy, long expectedRevision, CancellationToken cancellationToken = default)
        {
            if (_policy?.Revision != expectedRevision)
            {
                throw new ActionPolicyConcurrencyException(
                    policy.EngagementId,
                    new InvalidOperationException("revision mismatch"));
            }

            _policy = policy;
            return Task.CompletedTask;
        }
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

    private sealed class ThrowingAuditLog : IAuditLog
    {
        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("audit store unavailable");

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}