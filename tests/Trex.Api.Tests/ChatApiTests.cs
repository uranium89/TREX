using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Chat;
using Trex.Application.Findings;
using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Domain.Governance;
using Trex.Domain.Graph;
using Trex.Infrastructure.Graph;
using Trex.Infrastructure.Persistence;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class ChatApiTests(ApiFactory factory)
{
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Conversations_and_messages_are_tenant_scoped_and_deterministic()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("operator-1", tenant);
        var otherClient = Client("operator-2", other);
        var engagement = await CreateEngagementAsync(client, "Chat target");
        var finding = await PostAsync<FindingListItem>(
            client,
            $"/api/governance/engagements/{engagement.Id}/findings",
            new CreateFindingRequest(
                "Reflected XSS", "Synthetic.", Vector, 8.0m, "CWE-79",
                "app.lab.example", 443, FindingSourceKind.Human, "chat-test"));

        var conversation = await PostAsync<ChatConversationSummary>(
            client,
            "/api/chat/conversations",
            new CreateChatConversationRequest("mainagent", engagement.Id, "Finding review"));

        var detail = await PostAsync<ChatConversationDetail>(
            client,
            $"/api/chat/conversations/{conversation.Id}/messages",
            new SendChatMessageRequest(
                "What should I check next?",
                References: [new ChatReference("finding", finding.Id.ToString("D"), finding.Title)]));
        Assert.Equal(2, detail.Messages.Count);
        Assert.Equal("User", detail.Messages[0].Role);
        Assert.Equal("Assistant", detail.Messages[1].Role);
        Assert.Contains("Advisory response", detail.Messages[1].Content);
        Assert.Contains("Reflected XSS", detail.Messages[1].Content);
        Assert.Contains("No target was contacted", detail.Messages[1].Content);
        Assert.Single(detail.Messages[1].References);
        Assert.Single(detail.Messages[1].ToolTraces);

        var list = await GetAsync<List<ChatConversationSummary>>(
            client, "/api/chat/conversations");
        Assert.Single(list);
        Assert.Equal(2, list[0].MessageCount);

        var references = await GetAsync<List<ChatReferenceItem>>(
            client, $"/api/chat/references?engagementId={engagement.Id:D}&q=XSS");
        Assert.Contains(references, item => item.Kind == "finding" && item.Id == finding.Id.ToString("D"));

        var otherList = await GetAsync<List<ChatConversationSummary>>(
            otherClient, "/api/chat/conversations");
        Assert.Empty(otherList);

        var crossTenant = await otherClient.GetAsync(
            $"/api/chat/conversations/{conversation.Id}");
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
    }

    [Fact]
    public async Task Hint_injection_rejects_out_of_scope_references()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var engagement = await CreateRunningEngagementAsync(creator, reviewer, "Hint target");
        var outOfScopeAsset = Guid.NewGuid();
        await SeedAssetAsync(tenant, engagement.Id, outOfScopeAsset, "198.51.100.99");

        var conversation = await PostAsync<ChatConversationSummary>(
            creator,
            "/api/chat/conversations",
            new CreateChatConversationRequest("planner", engagement.Id, "Hint review"));

        var denied = await creator.PostAsJsonAsync(
            $"/api/chat/conversations/{conversation.Id}/messages",
            new SendChatMessageRequest(
                "Focus on this host",
                InjectAsHint: true,
                References: [new ChatReference("asset", outOfScopeAsset.ToString("D"), "198.51.100.99")]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var detail = await GetAsync<ChatConversationDetail>(
            creator, $"/api/chat/conversations/{conversation.Id}");
        Assert.Empty(detail.Messages);
    }

    private async Task SeedAssetAsync(
        string tenantId,
        Guid engagementId,
        Guid assetId,
        string host)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        dbContext.GraphAssets.Add(new GraphAssetRecord
        {
            Id = assetId,
            TenantId = tenantId,
            EngagementId = engagementId,
            Type = AssetType.Host,
            Value = host,
            Source = "test",
            Provenance = "chat",
            DiscoveredAtUtc = DateTimeOffset.UtcNow
        });
        await dbContext.SaveChangesAsync();
    }

    private static async Task<EngagementWorkspaceRow> CreateEngagementAsync(
        HttpClient client,
        string name) =>
        await PostAsync<EngagementWorkspaceRow>(
            client,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest(name));

    private static async Task<EngagementWorkspaceRow> CreateRunningEngagementAsync(
        HttpClient creator,
        HttpClient reviewer,
        string name)
    {
        var row = await CreateEngagementAsync(creator, name);
        await PostAsync<EngagementListItem>(
            creator, $"/api/governance/engagements/{row.Id}/submit", new TransitionRequest());
        await PostAsync<EngagementListItem>(
            creator, $"/api/governance/engagements/{row.Id}/approve", new TransitionRequest());
        var now = DateTimeOffset.UtcNow;
        var roe = await PostAsync<RoeSummary>(
            creator,
            $"/api/governance/engagements/{row.Id}/roe",
            new CreateRoeRequest(
                "Example Customer",
                new string('a', 64),
                "signature-id=test",
                now.AddHours(-1),
                now.AddHours(2),
                "UTC",
                ["203.0.113.10"],
                [],
                [ActionClass.Passive, ActionClass.ActiveRead],
                [new RateLimitRequest("actions", 60, 60)]));
        (await reviewer.PostAsync(
            $"/api/governance/engagements/{row.Id}/roe/{roe.Version}/approve", null))
            .EnsureSuccessStatusCode();
        await creator.PutAsJsonAsync(
            $"/api/governance/engagements/{row.Id}/policy",
            new ConfigureActionPolicyRequest(new Dictionary<ActionClass, ApprovalMode>
            {
                [ActionClass.Passive] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
                [ActionClass.Destructive] = ApprovalMode.RequireApproval
            }),
            JsonOptions);
        await PostAsync<EngagementListItem>(
            creator, $"/api/governance/engagements/{row.Id}/start", new TransitionRequest());
        return row;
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

    private HttpClient Client(string actorId, string tenantId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", actorId);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenantId);
        return client;
    }

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";
}