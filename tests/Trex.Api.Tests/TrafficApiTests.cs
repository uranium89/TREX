using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Governance.Contracts;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Domain.Governance;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class TrafficApiTests(ApiFactory factory)
{
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Ingest_redacts_secrets_denies_scope_and_isolates_tenants()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var creator = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var otherClient = Client("operator-2", other);
        var engagement = await CreateRunningEngagementAsync(creator, reviewer, "Traffic target");

        var ingest = await creator.PostAsJsonAsync(
            "/api/traffic/ingest",
            new TrafficIngestRequest(
                engagement.Id,
                [
                    Flow(
                        "203.0.113.10",
                        "/login",
                        requestHeaders: new Dictionary<string, string>
                        {
                            ["Authorization"] = "Bearer super-secret-token",
                            ["Cookie"] = "session=abc123",
                            ["Content-Type"] = "text/plain"
                        },
                        responseHeaders: new Dictionary<string, string>
                        {
                            ["Set-Cookie"] = "session=abc123",
                            ["Content-Type"] = "text/html"
                        },
                        responseBody: "Welcome to the unsafe-response-body page")
                ]),
            JsonOptions);
        ingest.EnsureSuccessStatusCode();

        var list = await GetAsync<TrafficFlowPage>(creator, "/api/traffic?page=1&pageSize=50");
        Assert.Equal(1, list.Total);
        var flow = list.Items[0];
        Assert.DoesNotContain("super-secret-token", flow.RedactedRequestHeaders);
        Assert.DoesNotContain("abc123", flow.RedactedRequestHeaders);
        Assert.Contains("[REDACTED]", flow.RedactedRequestHeaders);
        Assert.DoesNotContain("abc123", flow.RedactedResponseHeaders);

        var detail = await GetAsync<TrafficDetailView>(
            creator, $"/api/traffic/{flow.Id}");
        Assert.Contains("[REDACTED]", detail.RequestHeaders);
        Assert.DoesNotContain("super-secret-token", detail.ResponseHeaders);

        var raw = await creator.GetAsync($"/api/traffic/{flow.Id}?raw=true");
        Assert.Equal(HttpStatusCode.Forbidden, raw.StatusCode);

        var otherList = await GetAsync<TrafficFlowPage>(otherClient, "/api/traffic?page=1&pageSize=50");
        Assert.Equal(0, otherList.Total);

        var denied = await creator.PostAsJsonAsync(
            "/api/traffic/ingest",
            new TrafficIngestRequest(
                engagement.Id,
                [Flow("out-of-scope.example", "/", responseBody: "denied")]),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var oversized = await creator.PostAsJsonAsync(
            "/api/traffic/ingest",
            new TrafficIngestRequest(
                engagement.Id,
                Enumerable.Range(0, 51)
                    .Select(index => Flow("203.0.113.10", $"/{index}", responseBody: "body"))
                    .ToArray()),
            JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
    }

    [Fact]
    public async Task Linking_traffic_attaches_context_but_does_not_verify_the_finding()
    {
        var tenant = NewTenant();
        var creator = Client("operator-1", tenant);
        var reviewer = Client("reviewer-1", tenant);
        var engagement = await CreateRunningEngagementAsync(creator, reviewer, "Link target");
        var finding = await PostAsync<FindingListItem>(
            creator,
            $"/api/governance/engagements/{engagement.Id}/findings",
            new CreateFindingRequest(
                "Injected response",
                "The response reflects the request.",
                Vector,
                7.1m,
                "CWE-79",
                "203.0.113.10",
                443,
                FindingSourceKind.Human,
                "traffic-test"));
        await PostAsync<FindingListItem>(
            reviewer,
            $"/api/governance/findings/{finding.Id}/severity",
            new ReviewFindingSeverityRequest(Vector, 7.1m));

        await creator.PostAsJsonAsync(
            "/api/traffic/ingest",
            new TrafficIngestRequest(
                engagement.Id,
                [Flow("203.0.113.10", "/search", responseBody: "reflected quote from traffic")]),
            JsonOptions);
        var list = await GetAsync<TrafficFlowPage>(creator, "/api/traffic?page=1&pageSize=10");
        var flow = list.Items[0];

        var link = await creator.PostAsJsonAsync(
            "/api/traffic/link-finding",
            new LinkTrafficToFindingRequest(
                [flow.Id],
                finding.Id,
                "reflected quote from traffic"),
            JsonOptions);
        await EnsureSuccessAsync(link);

        // Manually ingested traffic is caller-supplied: it is linked as context only and
        // can never move the finding to Verified.
        var detail = await GetAsync<FindingDetailView>(
            creator, $"/api/governance/findings/{finding.Id}");
        Assert.Equal(FindingStatus.Proposed, detail.Finding.Status);
        Assert.Empty(detail.Evidence);

        var updated = await GetAsync<TrafficFlowPage>(creator, "/api/traffic?page=1&pageSize=10");
        Assert.NotNull(updated.Items[0].EvidenceId);
    }

    private static TrafficIngestEntry Flow(
        string host,
        string path,
        IReadOnlyDictionary<string, string>? requestHeaders = null,
        IReadOnlyDictionary<string, string>? responseHeaders = null,
        string? responseBody = null,
        string method = "GET") =>
        new(
            method,
            $"https://{host}{path}",
            host,
            443,
            200,
            "text/html",
            responseBody?.Length ?? 0,
            requestHeaders ?? new Dictionary<string, string> { ["Content-Type"] = "text/plain" },
            null,
            responseHeaders ?? new Dictionary<string, string> { ["Content-Type"] = "text/html" },
            responseBody);

    private static async Task<EngagementWorkspaceRow> CreateRunningEngagementAsync(
        HttpClient creator,
        HttpClient reviewer,
        string name)
    {
        var row = await PostAsync<EngagementWorkspaceRow>(
            creator,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest(name));
        await PostAsync<EngagementListItem>(
            creator, $"/api/governance/engagements/{row.Id}/submit", new TransitionRequest());
        await PostAsync<EngagementListItem>(
            reviewer, $"/api/governance/engagements/{row.Id}/approve", new TransitionRequest());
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
                ["admin.lab.example"],
                [ActionClass.Passive, ActionClass.ActiveRead],
                [new RateLimitRequest("actions", 60, 60)]));
        var approve = await reviewer.PostAsync(
            $"/api/governance/engagements/{row.Id}/roe/{roe.Version}/approve", null);
        approve.EnsureSuccessStatusCode();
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
            throw new InvalidOperationException(
                $"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }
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