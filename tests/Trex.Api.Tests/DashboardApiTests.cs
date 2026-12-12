using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Domain.Governance;
using Trex.Domain.Llm;
using Trex.Infrastructure.Findings;
using Trex.Infrastructure.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class DashboardApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Dashboard_aggregates_are_tenant_scoped()
    {
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        var clientA = Client("operator-a", tenantA);
        var clientB = Client("operator-b", tenantB);

        var engagementA = await CreateEngagementAsync(clientA, "Alpha engagement");
        await TransitionAsync(clientA, engagementA.Id, "submit");
        await CreateApprovalAsync(clientA, engagementA.Id);
        await CreateEngagementAsync(clientB, "Beta engagement");

        await SeedFindingsAsync(tenantA, engagementA.Id, (9.4m, FindingStatus.Verified), (7.2m, FindingStatus.Proposed));
        await SeedFindingsAsync(tenantB, Guid.NewGuid(), (5.0m, FindingStatus.Proposed));
        await SeedBudgetAsync(tenantA, engagementA.Id, tokensUsed: 1_250);

        var dashboardA = await GetDashboardAsync(clientA);
        Assert.Equal(1, dashboardA.EngagementsByState.PendingApproval);
        Assert.Equal(0, dashboardA.EngagementsByState.Draft);
        Assert.Equal(1, dashboardA.PendingApprovalsCount);
        Assert.Equal(2, dashboardA.FindingsBySeverity.Total);
        Assert.Equal(1, dashboardA.FindingsBySeverity.Critical);
        Assert.Equal(1, dashboardA.FindingsBySeverity.High);
        Assert.Equal(1, dashboardA.FindingsBySeverity.VerifiedCount);
        Assert.Equal(1, dashboardA.FindingsBySeverity.PendingCount);
        Assert.Equal(1_250, dashboardA.TotalTokensUsed);
        Assert.Equal(1, dashboardA.TotalActiveWorkers);
        Assert.Contains(dashboardA.ActiveEngagements, item => item.Id == engagementA.Id);
        Assert.DoesNotContain(dashboardA.ActiveEngagements, item => item.Name == "Beta engagement");
        Assert.All(dashboardA.RecentAudit, entry =>
            Assert.True(entry.EngagementId is null || entry.EngagementId == engagementA.Id.ToString("D")));

        var dashboardB = await GetDashboardAsync(clientB);
        Assert.Equal(1, dashboardB.EngagementsByState.Draft);
        Assert.Equal(0, dashboardB.PendingApprovalsCount);
        Assert.Equal(1, dashboardB.FindingsBySeverity.Total);
        Assert.Equal(1, dashboardB.FindingsBySeverity.Medium);
        Assert.Equal(0, dashboardB.TotalTokensUsed);
        Assert.DoesNotContain(dashboardB.ActiveEngagements, item => item.Id == engagementA.Id);
        Assert.DoesNotContain(dashboardB.RecentAudit, entry =>
            entry.EngagementId == engagementA.Id.ToString("D"));
    }

    [Fact]
    public async Task Dashboard_reflects_global_stop_posture()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);

        try
        {
            var stopped = await client.PostAsJsonAsync(
                "/api/governance/stop/global",
                new StopRequest("dashboard drill"),
                JsonOptions);
            stopped.EnsureSuccessStatusCode();

            var active = await GetDashboardAsync(client);
            Assert.True(active.GlobalStopActive);
            Assert.Equal("dashboard drill", active.GlobalStopReason);

            var cleared = await client.PostAsync("/api/governance/clear-global-stop", null);
            cleared.EnsureSuccessStatusCode();

            var resumed = await GetDashboardAsync(client);
            Assert.False(resumed.GlobalStopActive);
            Assert.Null(resumed.GlobalStopReason);
        }
        finally
        {
            await client.PostAsync("/api/governance/clear-global-stop", null);
        }
    }

    private static async Task<DashboardSummaryView> GetDashboardAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/governance/dashboard");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<DashboardSummaryView>(JsonOptions))!;
    }

    private static async Task<EngagementListItem> CreateEngagementAsync(
        HttpClient client,
        string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements",
            new CreateEngagementRequest(name),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<EngagementListItem>(JsonOptions))!;
    }

    private static async Task TransitionAsync(HttpClient client, Guid id, string action)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{id}/{action}",
            new TransitionRequest(),
            JsonOptions);
        response.EnsureSuccessStatusCode();
    }

    private static async Task CreateApprovalAsync(HttpClient client, Guid engagementId)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{engagementId}/approvals",
            new CreateApprovalRequest(
                "http.get",
                ActionClass.ActiveRead,
                "app.lab.example",
                443,
                "Dashboard approval.",
                DateTimeOffset.UtcNow.AddMinutes(10)),
            JsonOptions);
        response.EnsureSuccessStatusCode();
    }

    private async Task SeedFindingsAsync(
        string tenantId,
        Guid engagementId,
        params (decimal Score, FindingStatus Status)[] findings)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        foreach (var (score, status) in findings)
        {
            dbContext.Findings.Add(new FindingRecord
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                EngagementId = engagementId,
                Title = "Seeded finding",
                Summary = "Synthetic dashboard finding.",
                Status = status,
                CvssV4Vector = "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                CvssScore = score,
                SeveritySource = FindingSeveritySource.HumanReviewed,
                AffectedHost = "app.lab.example",
                AffectedPort = 443,
                SourceKind = FindingSourceKind.Human,
                SourceReference = "dashboard-test",
                OriginalClaim = "Synthetic claim.",
                CreatedBy = "operator-a",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                Revision = 1
            });
        }

        await dbContext.SaveChangesAsync();
    }

    private async Task SeedBudgetAsync(string tenantId, Guid engagementId, long tokensUsed)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        dbContext.BudgetUsages.Add(new BudgetUsageRecord
        {
            TenantId = tenantId,
            EngagementId = engagementId,
            Scope = BudgetScope.Engagement,
            WorkerId = string.Empty,
            TokenCap = 100_000,
            TurnCap = 1_000,
            TokensUsed = tokensUsed,
            TurnsUsed = 12
        });
        dbContext.BudgetUsages.Add(new BudgetUsageRecord
        {
            TenantId = tenantId,
            EngagementId = engagementId,
            Scope = BudgetScope.Worker,
            WorkerId = "worker-1",
            TokenCap = 50_000,
            TurnCap = 500,
            TokensUsed = tokensUsed,
            TurnsUsed = 12
        });
        await dbContext.SaveChangesAsync();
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