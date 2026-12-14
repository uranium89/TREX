using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Agent;
using Trex.Application.Governance.Contracts;
using Trex.Domain.Engagements;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class RunnerCycleApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Start_enqueues_a_trigger_and_run_cycle_executes_the_baseline_plan()
    {
        var (creator, _, setup) = await CreateRunningUrlEngagementAsync();
        var buffer = factory.Services.GetRequiredService<PlannerTriggerBuffer>();
        var before = buffer.Count;

        await TransitionAsync(creator, setup.Engagement.Id, "pause");
        await TransitionAsync(creator, setup.Engagement.Id, "resume");
        Assert.True(buffer.Count > before, "Start/Resume must enqueue a planner trigger.");

        var summary = await PostAsync<RunnerCycleSummary>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle", new { });

        Assert.Equal(RunnerCycleStatus.Completed, summary.Status);
        Assert.True(summary.PlannedIntents > 0);
        Assert.True(summary.ExecutedIntents > 0);

        var status = await GetAsync<RunnerStatusView>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/runner-status");
        Assert.Equal(EngagementState.Running, status.State);
        Assert.True(status.FailedIntents > 0, "The test host has no LLM/sandbox provider.");
        Assert.Equal(0, status.PendingIntents);
    }

    [Fact]
    public async Task Stop_blocks_the_next_cycle()
    {
        var (creator, _, setup) = await CreateRunningUrlEngagementAsync();
        await PostAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/stop",
            new { reason = "operator stop" });

        var response = await creator.PostAsJsonAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle",
            new { },
            JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Runner_status_is_tenant_isolated()
    {
        var (_, _, setup) = await CreateRunningUrlEngagementAsync();
        var otherTenant = Client("operator-2", NewTenant());

        var response = await otherTenant.GetAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/runner-status");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<(HttpClient Creator, HttpClient Reviewer, UrlEngagementSetupResponse Setup)>
        CreateRunningUrlEngagementAsync()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        await PostAsync<JsonElement>(creator, "/api/system/tools/seed-web-defaults", new { });
        var setup = await CreateFromUrlAsync(creator);
        await TransitionAsync(creator, setup.Engagement.Id, "submit");
        await TransitionAsync(creator, setup.Engagement.Id, "approve");
        var roeApproval = await reviewer.PostAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/roe/{setup.DraftRoe.Version}/approve",
            null);
        await EnsureSuccessAsync(roeApproval);
        await TransitionAsync(creator, setup.Engagement.Id, "start");
        return (creator, reviewer, setup);
    }

    private static async Task<UrlEngagementSetupResponse> CreateFromUrlAsync(HttpClient client)
    {
        var now = DateTimeOffset.UtcNow;
        var response = await client.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            new CreateUrlEngagementRequest(
                "http://thaotinvu.com/",
                null,
                "Example Customer Security",
                new string('c', 64),
                "signature-id=test",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC"),
            JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content
            .ReadFromJsonAsync<UrlEngagementSetupResponse>(JsonOptions))!;
    }

    private static async Task TransitionAsync(HttpClient client, Guid id, string action)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/governance/engagements/{id}/{action}",
            new { },
            JsonOptions);
        await EnsureSuccessAsync(response);
    }

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, JsonOptions);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new Xunit.Sdk.XunitException(
                $"Expected success but got {(int)response.StatusCode}: {body}");
        }
    }
}