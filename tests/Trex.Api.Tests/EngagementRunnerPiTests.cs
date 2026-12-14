using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Trex.Application.Agent;
using Trex.Application.Engagements;
using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Application.Llm;
using Trex.Application.Tools;
using Trex.Domain.Audit;

namespace Trex.Api.Tests;

/// <summary>
/// Integration checks for the Pi branch of <see cref="EngagementRunnerCoordinator"/>: an active
/// Pi LLM profile must drive the cycle through <see cref="IPiAutonomousRunner"/> while keeping
/// WorkGate, RoE, budget, and stop-state gates intact, and non-Pi/absent profiles must keep the
/// existing planner and deterministic paths.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class EngagementRunnerPiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Active_pi_profile_drives_the_runner_and_stop_blocks_it()
    {
        var piRunner = new RecordingPiRunner();
        using var custom = PiFactory(piRunner);
        var tenant = NewTenant();
        using var creator = Client(custom, "operator-1", tenant);
        using var reviewer = Client(custom, "reviewer-1", tenant);
        var setup = await CreateReadyEngagementAsync(creator, reviewer);
        await ConfigureBudgetAsync(custom, tenant, setup.Engagement.Id);
        var profile = await CreateProfileAsync(creator, PiProfile());
        await ActivateAsync(creator, profile);

        var summary = await PostAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle", new { });

        Assert.Equal("Completed", summary.GetProperty("status").GetString());
        var piRequest = Assert.Single(piRunner.Requests);
        Assert.Equal(tenant, piRequest.TenantId);
        Assert.Equal("http://127.0.0.1:8099/", piRequest.TargetUrl);
        Assert.Contains("Passive", piRequest.PermittedActionClasses);
        Assert.Equal(20, piRequest.MaxTurns);
        Assert.NotNull(piRequest.RemainingTokenBudget);

        var intents = await GetAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/intents");
        Assert.Empty(intents.EnumerateArray());

        await PostAsync<JsonElement>(
            creator,
            $"/api/governance/engagements/{setup.Engagement.Id}/stop",
            new { reason = "pi test stop" });
        var blocked = await creator.PostAsJsonAsync(
            $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle", new { }, JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Single(piRunner.Requests);
    }

    [Fact]
    public async Task Non_pi_profile_keeps_the_planner_path_without_pi()
    {
        var piRunner = new RecordingPiRunner();
        using var custom = PiFactory(piRunner);
        var tenant = NewTenant();
        using var creator = Client(custom, "operator-1", tenant);
        using var reviewer = Client(custom, "reviewer-1", tenant);
        var setup = await CreateReadyEngagementAsync(creator, reviewer);
        var profile = await CreateProfileAsync(
            creator,
            new
            {
                name = "openai-profile",
                providerKind = "OpenAi",
                modelId = "gpt-test",
                baseUrl = (string?)null,
                apiKey = "sk-test-value-1234",
                requestsPerMinute = 60,
                requestsPerSecond = 1,
                priority = 10,
                thinkingMode = "off"
            });
        await ActivateAsync(creator, profile);

        var summary = await PostAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle", new { });

        Assert.Equal("NoWork", summary.GetProperty("status").GetString());
        Assert.Empty(piRunner.Requests);
        var intents = await GetAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/intents");
        Assert.Empty(intents.EnumerateArray());
    }

    [Fact]
    public async Task No_profile_keeps_the_deterministic_fallback()
    {
        var piRunner = new RecordingPiRunner();
        using var custom = PiFactory(piRunner);
        var tenant = NewTenant();
        using var creator = Client(custom, "operator-1", tenant);
        using var reviewer = Client(custom, "reviewer-1", tenant);
        var setup = await CreateReadyEngagementAsync(creator, reviewer);

        var seeded = await PostAsync<JsonElement>(creator, "/api/system/tools/seed-web-defaults", new { });
        var tool = seeded.GetProperty("tools").EnumerateArray()
            .First(item => item.GetProperty("name").GetString() == "web.http_inspect");
        await AllowToolAsync(custom, tenant, setup.Engagement.Id, tool);

        var summary = await PostAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/run-cycle", new { });

        Assert.True(summary.GetProperty("plannedIntents").GetInt32() >= 1);
        Assert.Empty(piRunner.Requests);
        var intents = await GetAsync<JsonElement>(
            creator, $"/api/governance/engagements/{setup.Engagement.Id}/intents");
        Assert.NotEmpty(intents.EnumerateArray());
    }

    private WebApplicationFactory<Program> PiFactory(IPiAutonomousRunner runner) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPiAutonomousRunner>();
                services.AddSingleton(runner);
            }));

    private static async Task<UrlEngagementSetupResponse> CreateReadyEngagementAsync(
        HttpClient creator,
        HttpClient reviewer)
    {
        var now = DateTimeOffset.UtcNow;
        var response = await creator.PostAsJsonAsync(
            "/api/governance/engagements/from-url",
            new CreateUrlEngagementRequest(
                "http://127.0.0.1:8099/",
                null,
                "Example Customer Security",
                new string('d', 64),
                "signature-id=m17-runner",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC"),
            JsonOptions);
        response.EnsureSuccessStatusCode();
        var setup = (await response.Content.ReadFromJsonAsync<UrlEngagementSetupResponse>(JsonOptions))!;

        var id = setup.Engagement.Id;
        await PostAsync<JsonElement>(creator, $"/api/governance/engagements/{id}/submit", new { });
        await PostAsync<JsonElement>(reviewer, $"/api/governance/engagements/{id}/approve", new { });
        await PostAsync<JsonElement>(
            reviewer, $"/api/governance/engagements/{id}/roe/{setup.DraftRoe.Version}/approve", new { });
        await PostAsync<JsonElement>(creator, $"/api/governance/engagements/{id}/start", new { });
        return setup;
    }

    private static async Task ConfigureBudgetAsync(
        WebApplicationFactory<Program> custom,
        string tenant,
        Guid engagementId)
    {
        await using var scope = custom.Services.CreateAsyncScope();
        await scope.ServiceProvider
            .GetRequiredService<BudgetService>()
            .ConfigureAsync(
                tenant,
                engagementId,
                engagementTokenCap: 100_000,
                engagementTurnCap: 20,
                workerTokenCap: 100_000,
                workerTurnCap: 20,
                wrapUpThresholdPercent: 10,
                new ActorContext("operator-1", AuditActorCategory.Human),
                "budget");
    }

    private static async Task AllowToolAsync(
        WebApplicationFactory<Program> custom,
        string tenant,
        Guid engagementId,
        JsonElement tool)
    {
        await using var scope = custom.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenant);
        await scope.ServiceProvider
            .GetRequiredService<ToolRegistryService>()
            .AllowToolAsync(
                tenant,
                engagementId,
                tool.GetProperty("id").GetGuid(),
                tool.GetProperty("version").GetInt32(),
                enabled: true,
                new ActorContext("operator-1", AuditActorCategory.Human),
                Guid.NewGuid().ToString("N"));
    }

    private static object PiProfile() => new
    {
        name = "pi-harness",
        providerKind = "Pi",
        modelId = "",
        baseUrl = (string?)null,
        apiKey = (string?)null,
        requestsPerMinute = 60,
        requestsPerSecond = 1,
        priority = 5,
        thinkingMode = "auto"
    };

    private static async Task<JsonElement> CreateProfileAsync(HttpClient client, object profile) =>
        await PostAsync<JsonElement>(client, "/api/system/llm/profiles", profile);

    private static async Task ActivateAsync(HttpClient client, JsonElement profile) =>
        await PostAsync<JsonElement>(
            client, $"/api/system/llm/profiles/{profile.GetProperty("id").GetGuid()}/activate", new { });

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body, JsonOptions);
        Assert.True(
            response.IsSuccessStatusCode,
            $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions))!;
    }

    private static HttpClient Client(
        WebApplicationFactory<Program> custom,
        string actor,
        string tenant)
    {
        var client = custom.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actor);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenant);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private sealed class RecordingPiRunner : IPiAutonomousRunner
    {
        public List<PiAutonomousRunRequest> Requests { get; } = [];

        public Task<PiAutonomousRunResult> RunEngagementCycleAsync(
            PiAutonomousRunRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new PiAutonomousRunResult(
                RunnerCycleStatus.Completed,
                "Pi completed a governed cycle.",
                ToolCallsExecuted: 2,
                InputTokens: 10,
                OutputTokens: 5,
                TotalTokens: 15,
                SummaryExcerpt: "done"));
        }
    }
}