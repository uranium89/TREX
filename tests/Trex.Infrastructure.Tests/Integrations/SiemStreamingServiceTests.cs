using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Integrations.Siem;
using Trex.Application.Time;
using Trex.Domain.Audit;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Integrations;

public sealed class SiemStreamingServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 4, 0, 0, TimeSpan.Zero);
    private static readonly AuthenticatedUser Admin =
        AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);
    private static readonly AuthenticatedUser Operator =
        AuthenticatedUser.Create("operator-1", "tenant-a", [TrexRole.Operator]);

    [Fact]
    public async Task Streams_only_the_tenant_events_and_delivers()
    {
        var harness = new Harness();
        harness.AddEvent("tenant-a", "engagement.started", Now.AddMinutes(-30));
        harness.AddEvent("tenant-a", "tool.invoked", Now.AddMinutes(-20));
        harness.AddEvent("tenant-b", "engagement.started", Now.AddMinutes(-10));

        var result = await harness.Service.StreamAsync(
            Admin, "tenant-a", Now.AddHours(-1), "corr");

        Assert.Equal(2, result.Delivered);
        Assert.Equal(0, result.Dropped);
        Assert.Equal(2, harness.Sink.LastBatch.Count);
        Assert.All(harness.Sink.LastBatch, item => Assert.Equal("tenant-a", item.TenantId));
    }

    [Fact]
    public void Cef_and_json_formats_are_stable_and_include_provenance()
    {
        var value = new SiemEvent(
            "tenant-a:42", "tenant-a", "tool.invoked", "Allowed", Now, "operator-1",
            "engagement-1", "Tool executed.");

        var cef = SiemStreamingService.FormatCef(value);
        var json = SiemStreamingService.FormatJson(value);

        Assert.StartsWith("CEF:0|TREX|TREX|1.0|tool.invoked|", cef, StringComparison.Ordinal);
        Assert.Contains("externalId=tenant-a:42", cef, StringComparison.Ordinal);
        Assert.Contains("\"eventId\":\"tenant-a:42\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret", cef, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Transient_sink_failures_are_retried()
    {
        var harness = new Harness();
        harness.AddEvent("tenant-a", "audit", Now);
        harness.Sink.Failures = 2;

        var result = await harness.Service.StreamAsync(Admin, "tenant-a", Now.AddHours(-1), "corr");

        Assert.Equal(1, result.Delivered);
        Assert.Equal(2, result.Retries);
        Assert.Equal(3, harness.Sink.Calls);
    }

    [Fact]
    public async Task Persistent_failures_are_dropped_and_audited()
    {
        var harness = new Harness();
        harness.AddEvent("tenant-a", "audit", Now);
        harness.Sink.Failures = 10;

        var result = await harness.Service.StreamAsync(Admin, "tenant-a", Now.AddHours(-1), "corr");

        Assert.Equal(0, result.Delivered);
        Assert.Equal(1, result.Dropped);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "siem.delivery.failed");
    }

    [Fact]
    public async Task Unauthorized_or_disabled_configuration_delivers_nothing()
    {
        var harness = new Harness();
        harness.AddEvent("tenant-a", "audit", Now);

        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.StreamAsync(Operator, "tenant-a", Now.AddHours(-1), "corr"));

        harness.Configuration.Disabled = true;
        var disabled = await harness.Service.StreamAsync(
            Admin, "tenant-a", Now.AddHours(-1), "corr");
        Assert.Equal(0, disabled.Delivered);
    }

    private sealed class Harness
    {
        public Harness()
        {
            Audit = new CapturingAuditLog();
            Configuration = new FakeConfigurationRepository();
            Sink = new FakeSink();
            var clock = new FixedClock();
            Service = new SiemStreamingService(
                new AuditService(Audit, clock),
                Configuration,
                Sink,
                new RbacAuthorizationService(),
                clock);
        }

        public CapturingAuditLog Audit { get; }

        public FakeConfigurationRepository Configuration { get; }

        public FakeSink Sink { get; }

        public SiemStreamingService Service { get; }

        public void AddEvent(string tenant, string action, DateTimeOffset at) =>
            Audit.Entries.Add(AuditEntry.Rehydrate(
                tenant, Audit.Entries.Count + 1, null, "actor-1", AuditActorCategory.Human,
                action, at, "corr", AuditOutcome.Allowed, "event", new string('0', 64),
                Guid.NewGuid().ToString("N")));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeConfigurationRepository : ISiemConfigurationRepository
    {
        public bool Disabled { get; set; }

        public Task<SiemConfiguration?> FindAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiemConfiguration?>(
                new SiemConfiguration(
                    tenantId, !Disabled, SiemFormat.Json, "https://siem.test", null));

        public Task SaveAsync(
            SiemConfiguration configuration, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeSink : ISiemSink
    {
        public int Calls { get; private set; }

        public int Failures { get; set; }

        public IReadOnlyList<SiemEvent> LastBatch { get; private set; } = [];

        public Task SendAsync(
            SiemConfiguration configuration,
            IReadOnlyList<SiemEvent> events,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls <= Failures)
            {
                throw new InvalidOperationException("sink unavailable");
            }

            LastBatch = events;
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            var entry = AuditEntry.Rehydrate(
                draft.TenantId, Entries.Count + 1, draft.EngagementId, draft.ActorId,
                draft.ActorCategory, draft.Action, draft.OccurredAtUtc, draft.CorrelationId,
                draft.Outcome, draft.Reason, new string('0', 64), Guid.NewGuid().ToString("N"));
            Entries.Add(entry);
            return Task.FromResult(entry);
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(
                Entries.Where(entry => entry.TenantId == tenantId).ToArray());

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}