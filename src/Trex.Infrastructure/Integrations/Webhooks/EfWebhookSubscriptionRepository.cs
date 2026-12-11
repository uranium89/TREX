using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Trex.Application.Integrations.Webhooks;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Integrations.Webhooks;

public sealed class WebhookSubscriptionRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public string SecretName { get; set; } = string.Empty;
    public string EventsJson { get; set; } = "[]";
    public bool IsEnabled { get; set; }

    public WebhookSubscription ToDomain() => new(
        TenantId, Id, Url, SecretName,
        JsonSerializer.Deserialize<string[]>(EventsJson) ?? [], IsEnabled);

    public static WebhookSubscriptionRecord FromDomain(WebhookSubscription subscription) => new()
    {
        TenantId = subscription.TenantId,
        Id = subscription.Id,
        Url = subscription.Url,
        SecretName = subscription.SecretName,
        EventsJson = JsonSerializer.Serialize(subscription.Events),
        IsEnabled = subscription.IsEnabled
    };
}

public sealed class EfWebhookSubscriptionRepository(TrexDbContext dbContext)
    : IWebhookSubscriptionRepository
{
    public async Task<IReadOnlyList<WebhookSubscription>> ListAsync(
        string tenantId, CancellationToken cancellationToken = default)
    {
        var records = await dbContext.WebhookSubscriptions
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddAsync(
        WebhookSubscription subscription, CancellationToken cancellationToken = default)
    {
        dbContext.WebhookSubscriptions.Add(WebhookSubscriptionRecord.FromDomain(subscription));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(
        WebhookSubscription subscription, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.WebhookSubscriptions
            .FirstOrDefaultAsync(
                item => item.TenantId == subscription.TenantId && item.Id == subscription.Id,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("Webhook subscription no longer exists.");
        record.Url = subscription.Url;
        record.SecretName = subscription.SecretName;
        record.EventsJson = JsonSerializer.Serialize(subscription.Events);
        record.IsEnabled = subscription.IsEnabled;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}