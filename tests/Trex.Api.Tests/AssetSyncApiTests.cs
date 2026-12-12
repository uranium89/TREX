using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class AssetSyncApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Preview_import_dedupes_and_never_authorizes_scope()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("admin", tenant);
        var otherClient = Client("admin", other);
        const string payload = """
            [{"type":"host","value":"app.lab.example"},{"type":"ip","value":"203.0.113.10"}]
            """;

        var preview = await PostAsync<AssetSyncPreviewResult>(
            client,
            "/api/assets/sync/preview",
            new AssetSyncPreviewRequest(payload, "auto"));
        Assert.Equal(2, preview.NewAssetsCount);

        var imported = await PostAsync<AssetSyncPreviewResult>(
            client,
            "/api/assets/sync/import",
            new AssetSyncImportRequest(preview.Items));
        Assert.Equal(2, imported.NewAssetsCount);

        var again = await PostAsync<AssetSyncPreviewResult>(
            client,
            "/api/assets/sync/preview",
            new AssetSyncPreviewRequest(payload, "auto"));
        Assert.Equal(0, again.NewAssetsCount);
        Assert.Equal(2, again.DuplicateSkippedCount);

        var otherPreview = await PostAsync<AssetSyncPreviewResult>(
            otherClient,
            "/api/assets/sync/preview",
            new AssetSyncPreviewRequest(payload, "auto"));
        Assert.Equal(2, otherPreview.NewAssetsCount);

        var history = await GetAsync<List<AssetSyncHistoryItem>>(
            client, "/api/assets/sync/history");
        Assert.NotEmpty(history);
        Assert.Empty(await GetAsync<List<AssetSyncHistoryItem>>(
            otherClient, "/api/assets/sync/history"));
    }

    [Fact]
    public async Task Connector_ssrf_is_blocked()
    {
        var client = Client("admin", NewTenant());
        var response = await client.PostAsJsonAsync(
            "/api/assets/sync/preview",
            new AssetSyncPreviewRequest(ConnectorUrl: "http://169.254.169.254/latest/meta-data"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Staging_creates_only_a_draft_roe()
    {
        var tenant = NewTenant();
        var client = Client("admin", tenant);
        var engagement = await PostAsync<EngagementWorkspaceRow>(
            client,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest("Sync stage target"));

        var result = await PostAsync<AssetSyncStageResult>(
            client,
            "/api/assets/sync/stage-roe",
            new AssetSyncStageRequest(
                engagement.Id,
                [
                    new AssetSyncItem("host", "app.lab.example"),
                    new AssetSyncItem("ip", "203.0.113.10")
                ],
                "Example Customer"));
        Assert.Equal(1, result.RoeVersion);
        Assert.Equal(2, result.RuleCount);

        var roes = await GetAsync<List<RoeSummary>>(
            client, $"/api/governance/engagements/{engagement.Id}/roe");
        var draft = Assert.Single(roes);
        Assert.Equal(RoeStatus.Draft, draft.Status);
        Assert.Contains(draft.AllowRules, rule => rule == "app.lab.example");
        Assert.Contains(draft.AllowRules, rule => rule == "203.0.113.10");

        var detail = await GetAsync<EngagementDetailView>(
            client, $"/api/governance/engagements/{engagement.Id}");
        Assert.Null(detail.ApprovedRoe);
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