using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Findings;
using Trex.Application.Governance.Contracts;
using Trex.Domain.Findings;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class FindingWorkspaceApiTests(ApiFactory factory)
{
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Findings_are_listed_filtered_and_tenant_scoped()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var client = Client("operator-1", tenant);
        var otherClient = Client("operator-2", other);
        var engagement = await CreateEngagementAsync(client, "Finding target");

        var critical = await CreateFindingAsync(
            client, engagement.Id, "Reflected XSS", 9.4m, "app.lab.example");
        await CreateFindingAsync(client, engagement.Id, "Missing header", 3.1m, "www.lab.example");

        var all = await SearchAsync(client, string.Empty);
        Assert.Equal(2, all.Total);
        Assert.Equal(engagement.Id, all.Items[0].EngagementId);

        var criticalOnly = await SearchAsync(client, "severity=Critical");
        Assert.Single(criticalOnly.Items);
        Assert.Equal(critical.Id, criticalOnly.Items[0].Id);

        var byHost = await SearchAsync(client, "q=app.lab");
        Assert.Single(byHost.Items);

        var proposed = await SearchAsync(client, "status=Proposed");
        Assert.Equal(2, proposed.Total);

        var otherList = await SearchAsync(otherClient, string.Empty);
        Assert.Empty(otherList.Items);

        var detail = await GetAsync<FindingDetailView>(
            client, $"/api/governance/findings/{critical.Id}");
        Assert.Equal(critical.Id, detail.Finding.Id);
        Assert.Single(detail.Transitions);
        Assert.Equal("Created", detail.Transitions[0].Kind);
        Assert.Empty(detail.Retests);

        var crossTenant = await otherClient.GetAsync(
            $"/api/governance/findings/{critical.Id}");
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
    }

    [Fact]
    public async Task Severity_review_is_recorded_and_retest_of_unverified_is_denied()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var engagement = await CreateEngagementAsync(client, "Severity target");
        var finding = await CreateFindingAsync(
            client, engagement.Id, "Weak TLS", 5.0m, "tls.lab.example");

        var reviewed = await PostAsync<FindingListItem>(
            client,
            $"/api/governance/findings/{finding.Id}/severity",
            new ReviewFindingSeverityRequest(Vector, 8.1m));
        Assert.Equal(8.1m, reviewed.CvssScore);
        Assert.Equal("High", reviewed.Severity);

        var transitions = await GetAsync<List<FindingTransitionView>>(
            client, $"/api/governance/findings/{finding.Id}/transitions");
        Assert.Contains(transitions, transition => transition.Kind == "SeverityReviewed");

        var retest = await client.PostAsJsonAsync(
            $"/api/governance/findings/{finding.Id}/retests",
            new CreateFindingRetestRequest(
                FindingRetestResult.CannotConfirm,
                "manual",
                1,
                Trex.Domain.Governance.ActionClass.ActiveRead,
                Notes: "Not verified yet."),
            JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, retest.StatusCode);
    }

    private static async Task<FindingPage> SearchAsync(HttpClient client, string query)
    {
        var suffix = string.IsNullOrWhiteSpace(query) ? string.Empty : $"&{query}";
        return await GetAsync<FindingPage>(
            client, $"/api/governance/findings?page=1&pageSize=20{suffix}");
    }

    private static async Task<EngagementWorkspaceRow> CreateEngagementAsync(
        HttpClient client,
        string name) =>
        await PostAsync<EngagementWorkspaceRow>(
            client,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest(name));

    private static async Task<FindingListItem> CreateFindingAsync(
        HttpClient client,
        Guid engagementId,
        string title,
        decimal score,
        string host) =>
        await PostAsync<FindingListItem>(
            client,
            $"/api/governance/engagements/{engagementId}/findings",
            new CreateFindingRequest(
                title,
                "Synthetic finding for the workspace API test.",
                Vector,
                score,
                "CWE-79",
                host,
                443,
                FindingSourceKind.Human,
                "test-reference"));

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