using System.Security.Cryptography;
using System.Text;

using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Integrations.Webhooks;

public sealed record WebhookSubscription(
    string TenantId,
    Guid Id,
    string Url,
    string SecretName,
    IReadOnlyList<string> Events,
    bool IsEnabled);

public interface IWebhookSubscriptionRepository
{
    Task<IReadOnlyList<WebhookSubscription>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddAsync(WebhookSubscription subscription, CancellationToken cancellationToken = default);

    Task SaveAsync(WebhookSubscription subscription, CancellationToken cancellationToken = default);
}

public sealed record WebhookEvent(
    string Id,
    string TenantId,
    string Type,
    DateTimeOffset OccurredAtUtc,
    string PayloadJson);

public sealed record WebhookDeliveryResult(
    Guid SubscriptionId,
    string EventId,
    bool Delivered,
    int Attempts,
    string? Error);

public interface IWebhookSecretSource
{
    Task<string> GetAsync(
        string tenantId,
        string secretName,
        CancellationToken cancellationToken = default);
}

public interface IWebhookSender
{
    Task SendAsync(
        string url,
        IReadOnlyDictionary<string, string> headers,
        string body,
        CancellationToken cancellationToken = default);
}

/// <summary>HMAC-SHA256 timestamped signatures with replay protection.</summary>
public static class WebhookSignature
{
    public const string Header = "X-Trex-Signature";
    public const string TimestampHeader = "X-Trex-Timestamp";
    public const string EventHeader = "X-Trex-Event-Id";

    public static string Sign(string secret, long timestamp, string body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        var mac = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes($"{timestamp}.{body}"));
        return "v1=" + Convert.ToHexStringLower(mac);
    }

    public static bool Verify(
        string secret,
        long timestamp,
        string body,
        string signature,
        DateTimeOffset now,
        TimeSpan tolerance)
    {
        if (tolerance <= TimeSpan.Zero
            || Math.Abs(now.ToUnixTimeSeconds() - timestamp) > (long)tolerance.TotalSeconds)
        {
            return false;
        }

        var expected = Sign(secret, timestamp, body);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(signature));
    }
}

/// <summary>
/// Delivers selected events to tenant webhook subscriptions with stable event ids, bounded
/// retries, HMAC signatures, timestamp replay guidance, and audit. Disabled/revoked
/// subscriptions receive nothing.
/// </summary>
public sealed class WebhookDispatcher
{
    private const int MaxAttempts = 3;

    private readonly IWebhookSubscriptionRepository _subscriptions;
    private readonly IWebhookSecretSource _secrets;
    private readonly IWebhookSender _sender;
    private readonly IAuthorizationService _authorization;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public WebhookDispatcher(
        IWebhookSubscriptionRepository subscriptions,
        IWebhookSecretSource secrets,
        IWebhookSender sender,
        IAuthorizationService authorization,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _subscriptions = subscriptions ?? throw new ArgumentNullException(nameof(subscriptions));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task<IReadOnlyList<WebhookDeliveryResult>> DispatchAsync(
        AuthenticatedUser user,
        string tenantId,
        WebhookEvent webhookEvent,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(webhookEvent);
        _authorization.EnsureTenant(user, tenantId);
        _authorization.EnsurePermission(user, Capability.ManageIntegrations);
        TenantGuard.Ensure(_tenant, tenantId);

        var subscriptions = await _subscriptions.ListAsync(tenantId, cancellationToken)
            .ConfigureAwait(false);
        var results = new List<WebhookDeliveryResult>();
        foreach (var subscription in subscriptions.Where(item => item.IsEnabled
            && (item.Events.Count == 0 || item.Events.Contains(webhookEvent.Type, StringComparer.Ordinal))))
        {
            string secret;
            try
            {
                secret = await _secrets.GetAsync(tenantId, subscription.SecretName, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await AuditAsync(
                    tenantId, user, "webhook.delivery.revoked",
                    $"Subscription {subscription.Id:D} secret unavailable; delivery skipped.",
                    correlationId, AuditOutcome.Denied, cancellationToken).ConfigureAwait(false);
                results.Add(new WebhookDeliveryResult(
                    subscription.Id, webhookEvent.Id, false, 0, "Secret unavailable."));
                continue;
            }

            var attempts = 0;
            var delivered = false;
            string? error = null;
            while (attempts < MaxAttempts)
            {
                attempts++;
                var timestamp = _clock.UtcNow.ToUnixTimeSeconds();
                var headers = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [WebhookSignature.EventHeader] = webhookEvent.Id,
                    [WebhookSignature.TimestampHeader] = timestamp.ToString(
                        System.Globalization.CultureInfo.InvariantCulture),
                    [WebhookSignature.Header] = WebhookSignature.Sign(
                        secret, timestamp, webhookEvent.PayloadJson),
                    ["Content-Type"] = "application/json"
                };
                try
                {
                    await _sender.SendAsync(
                        subscription.Url, headers, webhookEvent.PayloadJson, cancellationToken)
                        .ConfigureAwait(false);
                    delivered = true;
                    break;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    error = "Webhook endpoint failed.";
                    if (attempts < MaxAttempts)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(50 * attempts), cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            await AuditAsync(
                tenantId, user,
                delivered ? "webhook.delivered" : "webhook.delivery.failed",
                $"Subscription {subscription.Id:D} event {webhookEvent.Id}; delivered={delivered}; attempts={attempts}.",
                correlationId,
                delivered ? AuditOutcome.Allowed : AuditOutcome.Denied,
                cancellationToken).ConfigureAwait(false);
            results.Add(new WebhookDeliveryResult(
                subscription.Id, webhookEvent.Id, delivered, attempts, error));
        }

        return results;
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        AuthenticatedUser user,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = user.Subject,
                ActorCategory = AuditActorCategory.Human,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}