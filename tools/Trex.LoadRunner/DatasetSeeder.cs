using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Agent;
using Trex.Application.Governance.Contracts;
using Trex.Domain.Agent;
using Trex.Domain.Governance;

namespace Trex.LoadRunner;

public sealed record LoadDataset(
    Guid RunningEngagementId,
    IReadOnlyList<Guid> EngagementIds);

/// <summary>Creates synthetic governance data. All targets are local, non-routable fixtures.</summary>
public sealed class DatasetSeeder(LoadTestHost host)
{
    public const string AllowedHost = "127.0.0.1";

    public const string DeniedHost = "192.0.2.1";

    public async Task<LoadDataset> SeedAsync(
        RunnerOptions options,
        CancellationToken cancellationToken = default)
    {
        var engagement = await CreateEngagementAsync("load running engagement", cancellationToken)
            .ConfigureAwait(false);
        await TransitionAsync(engagement.Id, "submit", cancellationToken).ConfigureAwait(false);
        await TransitionAsync(engagement.Id, "approve", cancellationToken).ConfigureAwait(false);
        var roe = await CreateRoeAsync(engagement.Id, cancellationToken).ConfigureAwait(false);
        await ApproveRoeAsync(engagement.Id, roe.Version, cancellationToken).ConfigureAwait(false);
        await ConfigurePolicyAsync(engagement.Id, cancellationToken).ConfigureAwait(false);
        await TransitionAsync(engagement.Id, "start", cancellationToken).ConfigureAwait(false);

        var ids = new List<Guid> { engagement.Id };
        for (var index = 0; index < options.SeedEngagements; index++)
        {
            var draft = await CreateEngagementAsync(
                $"load draft engagement {index}", cancellationToken).ConfigureAwait(false);
            ids.Add(draft.Id);
        }

        return new LoadDataset(engagement.Id, ids);
    }

    public async Task SeedIntentsAsync(
        Guid engagementId,
        int count,
        CancellationToken cancellationToken = default)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var plans = scope.ServiceProvider.GetRequiredService<IPlanRepository>();
        var now = DateTimeOffset.UtcNow;
        var plan = Plan.Create(
            host.TenantId,
            engagementId,
            $"load-plan-{Guid.NewGuid():N}",
            "Load test plan",
            "graph-load",
            "synthetic load fixture",
            "mock",
            now);

        var intents = new List<Intent>(count);
        for (var index = 0; index < count; index++)
        {
            intents.Add(Intent.Create(
                host.TenantId,
                engagementId,
                plan.Id,
                IntentKind.Recon,
                $"Synthetic recon intent {index}",
                AllowedHost,
                443,
                "http.get",
                ActionClass.Passive,
                "Synthetic load fixture; no real target traffic.",
                IntentPolicyOutcome.Allow,
                now));
        }

        await plans.SaveAsync(plan, intents, cancellationToken).ConfigureAwait(false);
    }

    private async Task<EngagementListItem> CreateEngagementAsync(
        string name,
        CancellationToken cancellationToken)
    {
        using var response = await host.OperatorClient.PostAsJsonAsync(
            "/api/governance/engagements",
            new CreateEngagementRequest(name),
            LoadJson.Options,
            cancellationToken).ConfigureAwait(false);
        return await ReadAsync<EngagementListItem>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<EngagementListItem> TransitionAsync(
        Guid engagementId,
        string action,
        CancellationToken cancellationToken)
    {
        using var response = await host.OperatorClient.PostAsJsonAsync(
            $"/api/governance/engagements/{engagementId}/{action}",
            new TransitionRequest(),
            LoadJson.Options,
            cancellationToken).ConfigureAwait(false);
        return await ReadAsync<EngagementListItem>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RoeSummary> CreateRoeAsync(
        Guid engagementId,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        using var response = await host.OperatorClient.PostAsJsonAsync(
            $"/api/governance/engagements/{engagementId}/roe",
            new CreateRoeRequest(
                "Load test authorizing party",
                new string('a', 64),
                "signature-id=load-test",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC",
                [AllowedHost],
                [DeniedHost],
                [ActionClass.Passive, ActionClass.ActiveRead, ActionClass.Destructive],
                [new RateLimitRequest("actions", 100_000, 60)]),
            LoadJson.Options,
            cancellationToken).ConfigureAwait(false);
        return await ReadAsync<RoeSummary>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RoeSummary> ApproveRoeAsync(
        Guid engagementId,
        int version,
        CancellationToken cancellationToken)
    {
        using var response = await host.ReviewerClient.PostAsync(
            $"/api/governance/engagements/{engagementId}/roe/{version}/approve",
            content: null,
            cancellationToken).ConfigureAwait(false);
        return await ReadAsync<RoeSummary>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ActionPolicySummary> ConfigurePolicyAsync(
        Guid engagementId,
        CancellationToken cancellationToken)
    {
        var modes = new Dictionary<ActionClass, ApprovalMode>
        {
            [ActionClass.Passive] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
            [ActionClass.Destructive] = ApprovalMode.RequireApproval
        };
        using var response = await host.OperatorClient.PutAsJsonAsync(
            $"/api/governance/engagements/{engagementId}/policy",
            new ConfigureActionPolicyRequest(modes),
            LoadJson.Options,
            cancellationToken).ConfigureAwait(false);
        return await ReadAsync<ActionPolicySummary>(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(
                $"Load fixture request failed with {(int)response.StatusCode}: {body}");
        }

        var result = await response.Content
            .ReadFromJsonAsync<T>(LoadJson.Options, cancellationToken)
            .ConfigureAwait(false);
        return result
            ?? throw new InvalidOperationException(
                $"Load fixture response was empty (status {(int)response.StatusCode}, {response.StatusCode}).");
    }
}