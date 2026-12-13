using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Integrations.Webhooks;
using Trex.Application.Time;
using Trex.Domain.Audit;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Integrations;

public sealed class WebhookDispatcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 5, 0, 0, TimeSpan.Zero);
    private static readonly AuthenticatedUser Admin =
        AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);
    private static readonly AuthenticatedUser Operator =
        AuthenticatedUser.Create("operator-1", "tenant-a", [TrexRole.Operator]);
    private const string Secret = "webhook-secret";

    [Fact]
    public void Signatures_validate_and_reject_replay_or_tampering()
    {
        var timestamp = Now.ToUnixTimeSeconds();
        var body = """{"event":"finding.verified"}""";
        var signature = WebhookSignature.Sign(Secret, timestamp, body);

        Assert.True(WebhookSignature.Verify(
            Secret, timestamp, body, signature, Now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(
            Secret, timestamp, body + "x", signature, Now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(
            Secret, timestamp, body, signature, Now.AddMinutes(10), TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public async Task Delivery_signs_the_body_and_is_retried_idempotently()
    {
        var harness = new Harness();
        harness.Sender.Failures = 2;
        var webhookEvent = new WebhookEvent(
            "evt-1", "tenant-a", "finding.verified", Now, """{"finding":"1"}""");

        var results = await harness.Dispatcher.DispatchAsync(Admin, "tenant-a", webhookEvent, "corr");

        Assert.Single(results);
        Assert.True(results[0].Delivered);
        Assert.Equal(3, results[0].Attempts);
        Assert.Equal("evt-1", harness.Sender.LastHeaders["X-Trex-Event-Id"]);
        var timestamp = long.Parse(harness.Sender.LastHeaders["X-Trex-Timestamp"], System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(WebhookSignature.Verify(
            Secret, timestamp, harness.Sender.LastBody,
            harness.Sender.LastHeaders["X-Trex-Signature"], Now, TimeSpan.FromMinutes(5)));
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "webhook.delivered");
    }

    [Fact]
    public async Task Persistent_failure_is_reported_and_audited()
    {
        var harness = new Harness();
        harness.Sender.Failures = 10;
        var webhookEvent = new WebhookEvent("evt-2", "tenant-a", "finding.verified", Now, "{}");

        var results = await harness.Dispatcher.DispatchAsync(Admin, "tenant-a", webhookEvent, "corr");

        Assert.False(results[0].Delivered);
        Assert.Equal(3, results[0].Attempts);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "webhook.delivery.failed");
    }

    [Fact]
    public async Task Disabled_subscriptions_and_missing_secrets_are_skipped()
    {
        var harness = new Harness();
        harness.Subscriptions.Items[0] = harness.Subscriptions.Items[0] with { IsEnabled = false };
        var webhookEvent = new WebhookEvent("evt-3", "tenant-a", "finding.verified", Now, "{}");

        var disabled = await harness.Dispatcher.DispatchAsync(Admin, "tenant-a", webhookEvent, "corr");
        Assert.Empty(disabled);

        harness.Subscriptions.Items[0] = harness.Subscriptions.Items[0] with { IsEnabled = true };
        harness.Secrets.Fail = true;
        var missing = await harness.Dispatcher.DispatchAsync(Admin, "tenant-a", webhookEvent, "corr");
        Assert.False(missing[0].Delivered);
        Assert.Equal(0, harness.Sender.Calls);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "webhook.delivery.revoked");
    }

    [Fact]
    public async Task Unauthorized_users_are_denied()
    {
        var harness = new Harness();
        var webhookEvent = new WebhookEvent("evt-4", "tenant-a", "finding.verified", Now, "{}");

        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Dispatcher.DispatchAsync(Operator, "tenant-a", webhookEvent, "corr"));
    }

    private sealed class Harness
    {
        public Harness()
        {
            Subscriptions = new InMemorySubscriptionRepository();
            Secrets = new FakeSecretSource();
            Sender = new FakeSender();
            Audit = new CapturingAuditLog();
            var clock = new FixedClock();
            Dispatcher = new WebhookDispatcher(
                Subscriptions,
                Secrets,
                Sender,
                new RbacAuthorizationService(),
                new AuditService(Audit, clock),
                clock);
        }

        public InMemorySubscriptionRepository Subscriptions { get; }

        public FakeSecretSource Secrets { get; }

        public FakeSender Sender { get; }

        public CapturingAuditLog Audit { get; }

        public WebhookDispatcher Dispatcher { get; }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class InMemorySubscriptionRepository : IWebhookSubscriptionRepository
    {
        public List<WebhookSubscription> Items { get; } =
        [
            new("tenant-a", Guid.NewGuid(), "https://hooks.test", "webhook-secret", [], true)
        ];

        public Task<IReadOnlyList<WebhookSubscription>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WebhookSubscription>>(
                Items.Where(item => item.TenantId == tenantId).ToArray());

        public Task AddAsync(
            WebhookSubscription subscription, CancellationToken cancellationToken = default)
        {
            Items.Add(subscription);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            WebhookSubscription subscription, CancellationToken cancellationToken = default)
        {
            var index = Items.FindIndex(item => item.Id == subscription.Id);
            if (index >= 0)
            {
                Items[index] = subscription;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeSecretSource : IWebhookSecretSource
    {
        public bool Fail { get; set; }

        public Task<string> GetAsync(
            string tenantId, string secretName, CancellationToken cancellationToken = default) =>
            Fail
                ? throw new InvalidOperationException("secret unavailable")
                : Task.FromResult(Secret);
    }

    private sealed class FakeSender : IWebhookSender
    {
        public int Calls { get; private set; }

        public int Failures { get; set; }

        public IReadOnlyDictionary<string, string> LastHeaders { get; private set; } =
            new Dictionary<string, string>();

        public string LastBody { get; private set; } = string.Empty;

        public Task SendAsync(
            string url,
            IReadOnlyDictionary<string, string> headers,
            string body,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls <= Failures)
            {
                throw new InvalidOperationException("endpoint unavailable");
            }

            LastHeaders = headers;
            LastBody = body;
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