using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;
using Trex.Application.Llm;
using Trex.Domain.Agent;
using Trex.Domain.Llm;
using Trex.Infrastructure.Agent;
using Trex.Infrastructure.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class LlmRecordingApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Ledger_reports_only_model_traces_for_the_current_tenant()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var engagement = Guid.NewGuid();
        await SeedAsync(tenant, engagement, [TraceSource.Model, TraceSource.Model, TraceSource.Tool], 500);
        await SeedAsync(other, Guid.NewGuid(), [TraceSource.Model], 999);

        var client = Client("operator-a", tenant);
        var page = await GetAsync<LlmRecordingPage>(
            client, "/api/governance/llm/recording?page=1&pageSize=20");
        Assert.Equal(2, page.Total);
        Assert.All(page.Items, item => Assert.Equal(engagement, item.EngagementId));
        Assert.Contains(page.Items, item => item.Outcome == "Failed");

        var summary = await GetAsync<LlmRecordingSummary>(
            client, "/api/governance/llm/recording/summary");
        Assert.Equal(2, summary.ModelCalls);
        Assert.Equal(1, summary.FailedCalls);
        Assert.Equal(500, summary.TotalTokens);
        Assert.Equal(1, summary.ActiveWorkers);

        var otherClient = Client("operator-b", other);
        var otherPage = await GetAsync<LlmRecordingPage>(
            otherClient, "/api/governance/llm/recording?page=1&pageSize=20");
        Assert.Equal(1, otherPage.Total);
        Assert.DoesNotContain(otherPage.Items, item => item.EngagementId == engagement);
    }

    private async Task SeedAsync(
        string tenantId,
        Guid engagementId,
        TraceSource[] sources,
        long tokens)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < sources.Length; index++)
        {
            dbContext.ExecutionTraces.Add(new ExecutionTraceRecord
            {
                TenantId = tenantId,
                EngagementId = engagementId,
                Id = Guid.NewGuid(),
                WorkerId = $"worker-{index}",
                Source = sources[index],
                Outcome = index == 0 && sources[index] == TraceSource.Model
                    ? TraceOutcome.Failed
                    : TraceOutcome.Allowed,
                Content = "redacted model summary",
                Provenance = "test",
                CreatedAtUtc = now.AddMinutes(-index),
                ExpiresAtUtc = now.AddDays(30)
            });
        }

        dbContext.BudgetUsages.Add(new BudgetUsageRecord
        {
            TenantId = tenantId,
            EngagementId = engagementId,
            Scope = BudgetScope.Engagement,
            WorkerId = string.Empty,
            TokenCap = 10_000,
            TurnCap = 100,
            TokensUsed = tokens,
            TurnsUsed = 3
        });
        dbContext.BudgetUsages.Add(new BudgetUsageRecord
        {
            TenantId = tenantId,
            EngagementId = engagementId,
            Scope = BudgetScope.Worker,
            WorkerId = "worker-0",
            TokenCap = 5_000,
            TurnCap = 50,
            TokensUsed = tokens,
            TurnsUsed = 3
        });
        await dbContext.SaveChangesAsync();
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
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