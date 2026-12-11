using Trex.Application.Audit;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Governance.Tests.Audit;

public sealed class AuditServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Redacts_before_appending()
    {
        var log = new CapturingAuditLog();
        var service = new AuditService(log, new FixedClock(Now));

        await service.AppendAsync(Draft(reason: "password=hunter2; scope=10.0.0.5", action: "auth token=abc123"));

        var captured = Assert.Single(log.Appended);
        Assert.Equal("auth token=[REDACTED]", captured.Action);
        Assert.Equal("password=[REDACTED]; scope=10.0.0.5", captured.Reason);
        Assert.Equal(Now, captured.OccurredAtUtc);
    }

    [Fact]
    public async Task Truncates_oversized_reason_with_marker()
    {
        var log = new CapturingAuditLog();
        var service = new AuditService(log, new FixedClock(Now));

        await service.AppendAsync(Draft(reason: new string('a', 2500)));

        var captured = Assert.Single(log.Appended);
        Assert.NotNull(captured.Reason);
        Assert.Equal(2000, captured.Reason!.Length);
        Assert.EndsWith("[truncated]", captured.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_required_fields_are_rejected()
    {
        var service = new AuditService(new CapturingAuditLog(), new FixedClock(Now));

        await Assert.ThrowsAsync<ArgumentException>(() => service.AppendAsync(Draft(actorId: "")));
        await Assert.ThrowsAsync<ArgumentException>(() => service.AppendAsync(Draft(action: " ")));
        await Assert.ThrowsAsync<ArgumentException>(() => service.AppendAsync(Draft(tenantId: "")));
        await Assert.ThrowsAsync<ArgumentException>(() => service.AppendAsync(Draft(correlationId: "")));
    }

    [Fact]
    public async Task Store_failure_is_surfaced_and_blocks_the_caller()
    {
        var service = new AuditService(new ThrowingAuditLog(), new FixedClock(Now));

        var exception = await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => service.AppendAsync(Draft()));

        Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Contains("must not continue", exception.Message, StringComparison.Ordinal);
    }

    private static AuditEntryDraft Draft(
        string tenantId = "tenant-a",
        string actorId = "human-1",
        string action = "engagement.transition",
        string correlationId = "corr-1",
        string? reason = "approved") => new()
        {
            TenantId = tenantId,
            EngagementId = "eng-1",
            ActorId = actorId,
            ActorCategory = AuditActorCategory.Human,
            Action = action,
            OccurredAtUtc = Now,
            CorrelationId = correlationId,
            Outcome = AuditOutcome.Allowed,
            Reason = reason
        };

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Appended { get; } = [];

        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            Appended.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId,
                1,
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
            string tenantId,
            string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }

    private sealed class ThrowingAuditLog : IAuditLog
    {
        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("database unavailable");

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId,
            string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}