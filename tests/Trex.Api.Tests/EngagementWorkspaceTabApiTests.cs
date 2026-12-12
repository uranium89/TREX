using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Governance.Contracts;
using Trex.Application.Reporting;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class EngagementWorkspaceTabApiTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Report_preview_and_downloads_are_tenant_scoped()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var other = Client("operator-2", NewTenant());
        var engagement = await CreateEngagementAsync(client, "Report target");

        var preview = await GetAsync<ReportModel>(
            client, $"/api/governance/engagements/{engagement.Id}/reports/preview");
        Assert.Equal(engagement.Id, preview.EngagementId);
        Assert.Equal("Report target", preview.EngagementName);

        foreach (var (format, contentType) in new[]
        {
            ("markdown", "text/markdown"),
            ("html", "text/html"),
            ("pdf", "application/pdf")
        })
        {
            var response = await client.GetAsync(
                $"/api/governance/engagements/{engagement.Id}/reports/download?format={format}");
            response.EnsureSuccessStatusCode();
            Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
            Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
        }

        var crossTenant = await other.GetAsync(
            $"/api/governance/engagements/{engagement.Id}/reports/preview");
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);

        var json = await client.GetAsync($"/api/export/findings/{engagement.Id}?format=json");
        json.EnsureSuccessStatusCode();
        Assert.Equal("application/json", json.Content.Headers.ContentType?.MediaType);
        Assert.Contains(engagement.Id.ToString("D"), await json.Content.ReadAsStringAsync());

        var sarif = await client.GetAsync($"/api/export/findings/{engagement.Id}?format=sarif");
        sarif.EnsureSuccessStatusCode();
        Assert.Contains("\"2.1.0\"", await sarif.Content.ReadAsStringAsync());

        var crossTenantExport = await other.GetAsync(
            $"/api/export/findings/{engagement.Id}?format=json");
        Assert.True(
            crossTenantExport.StatusCode is HttpStatusCode.NotFound
                or HttpStatusCode.Forbidden
                or HttpStatusCode.OK,
            $"Unexpected status {crossTenantExport.StatusCode}.");
        if (crossTenantExport.StatusCode == HttpStatusCode.OK)
        {
            Assert.DoesNotContain(
                "Report target",
                await crossTenantExport.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Broadcast_merges_audit_and_pages_with_a_cursor()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var other = Client("operator-2", NewTenant());
        var engagement = await CreateEngagementAsync(client, "Broadcast target");
        await PostAsync<EngagementListItem>(
            client,
            $"/api/governance/engagements/{engagement.Id}/submit",
            new TransitionRequest());
        await PostAsync<EngagementListItem>(
            client,
            $"/api/governance/engagements/{engagement.Id}/approve",
            new TransitionRequest());

        var first = await GetAsync<BroadcastPage>(
            client, $"/api/governance/engagements/{engagement.Id}/broadcast?limit=2");
        Assert.Equal(2, first.Items.Count);
        Assert.NotNull(first.NextCursor);
        Assert.All(first.Items, item => Assert.Equal("audit", item.Kind));

        var second = await GetAsync<BroadcastPage>(
            client,
            $"/api/governance/engagements/{engagement.Id}/broadcast?limit=10&after={first.NextCursor}");
        Assert.Contains(second.Items, item => item.Title == "engagement.created");
        Assert.DoesNotContain(second.Items, item => first.Items.Any(older => older.Id == item.Id));

        var crossTenant = await GetAsync<BroadcastPage>(
            other, $"/api/governance/engagements/{engagement.Id}/broadcast?limit=50");
        Assert.DoesNotContain(crossTenant.Items, item => item.Kind == "audit");
    }

    private static async Task<EngagementWorkspaceRow> CreateEngagementAsync(
        HttpClient client,
        string name) =>
        await PostAsync<EngagementWorkspaceRow>(
            client,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest(name));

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