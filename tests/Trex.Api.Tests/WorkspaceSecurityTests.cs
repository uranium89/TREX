using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Evidence;
using Trex.Application.Governance.Contracts;
using Trex.Application.Identity;
using Trex.Application.Tools;
using Trex.Application.Workspace;
using Trex.Domain.Agent;
using Trex.Infrastructure.Agent;
using Trex.Infrastructure.Persistence;

namespace Trex.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class WorkspaceSecurityTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task Workspace_rejects_traversal_binaries_and_redacts_text_secrets()
    {
        var tenant = NewTenant();
        var client = Client("operator-1", tenant);
        var engagement = await CreateEngagementAsync(client, "Workspace target");
        var root = EngagementDirectory(tenant, engagement.Id);
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(
            Path.Combine(root, "notes.txt"),
            "user=admin\npassword=supersecret\n");
        await File.WriteAllBytesAsync(Path.Combine(root, "image.png"), [0x89, 0x50, 0x4E, 0x47, 0]);

        var files = await GetAsync<List<WorkspaceEntry>>(
            client, $"/api/engagements/{engagement.Id}/workspace/files");
        Assert.Contains(files, item => item.Name == "notes.txt" && !item.IsDirectory);
        Assert.Contains(files, item => item.Name == "image.png");

        var preview = await GetAsync<WorkspacePreview>(
            client, $"/api/engagements/{engagement.Id}/workspace/preview?path=notes.txt");
        Assert.True(preview.Redacted);
        Assert.Contains("[REDACTED]", preview.Content);
        Assert.DoesNotContain("supersecret", preview.Content);

        var binary = await client.GetAsync(
            $"/api/engagements/{engagement.Id}/workspace/preview?path=image.png");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, binary.StatusCode);

        foreach (var path in new[] { "../etc/passwd", "..%2fetc%2fpasswd", "/etc/passwd" })
        {
            var denied = await client.GetAsync(
                $"/api/engagements/{engagement.Id}/workspace/preview?path={path}");
            Assert.True(
                denied.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest,
                $"{path} returned {denied.StatusCode}.");
        }
    }

    [Fact]
    public async Task Shared_browser_fails_closed_when_disabled()
    {
        var client = Client("operator-1", NewTenant());

        var status = await GetAsync<SharedBrowserStatusView>(client, "/api/browser/status");
        Assert.False(status.Enabled);

        var sessions = await client.GetAsync("/api/browser/sessions");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, sessions.StatusCode);

        var takeover = await client.PostAsJsonAsync(
            $"/api/browser/sessions/{Guid.NewGuid():D}/takeover", new { }, JsonOptions);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, takeover.StatusCode);
    }

    [Fact]
    public async Task Tool_execution_ledger_is_tenant_scoped()
    {
        var tenant = NewTenant();
        var other = NewTenant();
        var engagement = Guid.NewGuid();
        await SeedToolTraceAsync(tenant, engagement, "nmap");
        await SeedToolTraceAsync(other, Guid.NewGuid(), "sqlmap");

        var client = Client("operator-a", tenant);
        var page = await GetAsync<ToolExecutionPage>(
            client, $"/api/tools/executions?page=1&pageSize=25&engagementId={engagement:D}");
        Assert.Equal(1, page.Total);
        var item = page.Items[0];
        Assert.Equal(engagement, item.EngagementId);
        Assert.Equal("nmap", item.ToolName);
        Assert.Equal("203.0.113.10", item.Target);
        Assert.Equal(0, item.ExitCode);
        Assert.Equal(12, item.DurationMs);
        Assert.Equal("sha256:abc", item.ImageDigest);

        var otherClient = Client("operator-b", other);
        var otherPage = await GetAsync<ToolExecutionPage>(
            otherClient, "/api/tools/executions?page=1&pageSize=25");
        Assert.DoesNotContain(otherPage.Items, candidate => candidate.EngagementId == engagement);
    }

    private async Task SeedToolTraceAsync(string tenantId, Guid engagementId, string tool)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(tenantId);
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        dbContext.ExecutionTraces.Add(new ExecutionTraceRecord
        {
            TenantId = tenantId,
            EngagementId = engagementId,
            Id = Guid.NewGuid(),
            WorkerId = "worker-1",
            ToolName = tool,
            Source = TraceSource.Tool,
            Outcome = TraceOutcome.Allowed,
            Content = "redacted tool output",
            Provenance = "target=203.0.113.10;exit=0;durationMs=12;image=sha256:abc;args=nmap -sV",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(30)
        });
        await dbContext.SaveChangesAsync();
    }

    private string EngagementDirectory(string tenantId, Guid engagementId)
    {
        var tenantSegment = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(tenantId)))[..16];
        return Path.Combine(factory.WorkspaceRoot, tenantSegment, engagementId.ToString("D"));
    }

    private static async Task<EngagementWorkspaceRow> CreateEngagementAsync(
        HttpClient client, string name) =>
        await PostAsync<EngagementWorkspaceRow>(
            client,
            "/api/governance/engagements/workspace",
            new CreateWorkspaceEngagementRequest(name));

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