using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Integrations.Webhooks;
using Trex.Application.SystemSettings;
using Trex.Infrastructure.Observability;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class SystemConsoleApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Settings_round_trip_and_validate()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("admin", tenant);
        var otherClient = Client("admin", other);

        var defaults = await GetAsync<SystemSettingsView>(client, "/api/system/settings");
        Assert.Equal(4, defaults.DefaultMaxConcurrentWorkers);
        Assert.Equal("Balanced", defaults.NoiseProfile);

        var updated = await PutAsync<SystemSettingsView>(
            client,
            "/api/system/settings",
            new UpdateSystemSettingsRequest(
                9, "Quiet", 300_000, 120, 30_000, 12, 180));
        Assert.Equal(9, updated.DefaultMaxConcurrentWorkers);
        Assert.Equal("Quiet", updated.NoiseProfile);
        Assert.Equal(300_000, updated.DefaultTaskTokenBudget);

        Assert.Equal(
            9,
            (await GetAsync<SystemSettingsView>(client, "/api/system/settings"))
                .DefaultMaxConcurrentWorkers);
        Assert.Equal(
            4,
            (await GetAsync<SystemSettingsView>(otherClient, "/api/system/settings"))
                .DefaultMaxConcurrentWorkers);

        var invalid = await client.PutAsJsonAsync(
            "/api/system/settings",
            new UpdateSystemSettingsRequest(0, "Loud", 1, 1, 1, 1, 1),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Ssrf_check_blocks_metadata_and_allows_public()
    {
        var client = Client("admin", NewTenant());

        var blocked = await PostAsync<SsrfCheckResult>(
            client,
            "/api/system/settings/ssrf-check",
            new SsrfCheckRequest("http://169.254.169.254/latest/meta-data"));
        Assert.False(blocked.Allowed);

        var publicUrl = await PostAsync<SsrfCheckResult>(
            client,
            "/api/system/settings/ssrf-check",
            new SsrfCheckRequest("https://203.0.113.10/hook"));
        Assert.True(publicUrl.Allowed);
    }

    [Fact]
    public async Task Notification_channels_are_tenant_scoped_and_validated_without_network_calls()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("admin", tenant);
        var otherClient = Client("admin", other);
        var id = Guid.NewGuid();

        using (var scope = factory.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IWebhookSubscriptionRepository>();
            await repository.AddAsync(new WebhookSubscription(
                tenant,
                id,
                "https://203.0.113.10/hook",
                "webhook-secret",
                ["finding.created"],
                true));
        }

        var channels = await GetAsync<List<NotificationChannelView>>(
            client, "/api/system/notifications/channels");
        Assert.Contains(channels, channel => channel.Kind == "Webhook" && channel.Id == id);
        Assert.Empty(await GetAsync<List<NotificationChannelView>>(
            otherClient, "/api/system/notifications/channels"));

        var validated = await PostAsync<NotificationTestResult>(
            client,
            $"/api/system/notifications/Webhook/{id:D}/test",
            new { });
        Assert.Equal("validated", validated.Status);
        Assert.Contains("does not send", validated.Detail);
    }

    [Fact]
    public async Task Logs_endpoint_returns_redacted_buffer_entries()
    {
        var tenant = NewTenant();
        var client = Client("admin", tenant);
        var buffer = factory.Services.GetRequiredService<LogRingBuffer>();
        buffer.Add(DateTimeOffset.UtcNow, "Warning", "guard",
            "Authorization: Bearer abcd1234token");

        var logs = await GetAsync<List<SystemLogEntry>>(
            client, "/api/system/logs?limit=50&q=Authorization");
        Assert.Contains(logs, entry =>
            entry.Level == "Warning" && entry.Message.Contains("[REDACTED]"));
        Assert.DoesNotContain(logs, entry => entry.Message.Contains("abcd1234token"));
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PutAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PutAsJsonAsync(path, body, JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";
}