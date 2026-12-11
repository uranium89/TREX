using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Tools;

namespace Trex.AgentRuntime.Tests.Tools;

public sealed class ToolRegistryServiceTests
{
    private static readonly string[] RequiredFields = ["host", "port"];

    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Human = new("human-1", AuditActorCategory.Human);
    private static readonly Guid EngagementId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public async Task Human_registers_server_tool_and_allowlist_with_audit()
    {
        var harness = CreateHarness();
        var server = await harness.Service.RegisterServerAsync(
            "tenant-a", "local", "http://localhost:9000/mcp", 1, true, Human, "c1");
        var tool = await harness.Service.RegisterToolAsync(
            "tenant-a", "http.get", 1, "Read a URL.", ActionClass.Passive,
            Schema(), server.Id, "http_get", "host", "port", true, Human, "c2");
        var allowlist = await harness.Service.AllowToolAsync(
            "tenant-a", EngagementId, tool.Id, tool.Version, true, Human, "c3");

        Assert.True(allowlist.IsEnabled);
        Assert.Equal(3, harness.Audit.Entries.Count);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "tool.server.registered");
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "tool.registered");
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "tool.allowlist.changed");
    }

    [Fact]
    public async Task Model_actor_cannot_register_or_allow_tools()
    {
        var harness = CreateHarness();
        var model = new ActorContext("model-1", AuditActorCategory.Model);

        await Assert.ThrowsAsync<ToolRegistrationAuthorizationException>(
            () => harness.Service.RegisterServerAsync(
                "tenant-a", "local", "http://localhost:9000/mcp", 1, true, model, "c1"));
        await Assert.ThrowsAsync<ToolRegistrationAuthorizationException>(
            () => harness.Service.RegisterToolAsync(
                "tenant-a", "http.get", 1, "Read", ActionClass.Passive,
                Schema(), Guid.NewGuid(), "http_get", "host", "port", true, model, "c2"));
        await Assert.ThrowsAsync<ToolRegistrationAuthorizationException>(
            () => harness.Service.AllowToolAsync(
                "tenant-a", EngagementId, Guid.NewGuid(), 1, true, model, "c3"));
    }

    [Fact]
    public async Task Tool_requires_an_enabled_server_and_valid_schema()
    {
        var harness = CreateHarness();
        var server = await harness.Service.RegisterServerAsync(
            "tenant-a", "local", "http://localhost:9000/mcp", 1, false, Human, "c1");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Service.RegisterToolAsync(
                "tenant-a", "http.get", 1, "Read", ActionClass.Passive,
                Schema(), server.Id, "http_get", "host", "port", true, Human, "c2"));

        var enabled = await harness.Service.RegisterServerAsync(
            "tenant-a", "local2", "http://localhost:9001/mcp", 1, true, Human, "c3");
        await Assert.ThrowsAsync<ToolSchemaException>(
            () => harness.Service.RegisterToolAsync(
                "tenant-a", "bad", 1, "Bad", ActionClass.Passive,
                JsonSerializer.SerializeToElement(new { type = "object", properties = new { x = new { type = "nope" } } }),
                enabled.Id, "bad", "host", "port", true, Human, "c4"));
    }

    [Fact]
    public async Task Allowlist_must_match_the_exact_tool_version()
    {
        var harness = CreateHarness();
        var server = await harness.Service.RegisterServerAsync(
            "tenant-a", "local", "http://localhost:9000/mcp", 1, true, Human, "c1");
        var tool = await harness.Service.RegisterToolAsync(
            "tenant-a", "http.get", 2, "Read", ActionClass.Passive,
            Schema(), server.Id, "http_get", "host", "port", true, Human, "c2");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Service.AllowToolAsync(
                "tenant-a", EngagementId, tool.Id, 1, true, Human, "c3"));
    }

    private static Harness CreateHarness()
    {
        var audit = new CapturingAuditLog();
        var repository = new FakeToolRepository();
        var service = new ToolRegistryService(
            repository,
            new AuditService(audit, new FixedClock()),
            new FixedClock());
        return new Harness(service, audit);
    }

    private static JsonElement Schema() => JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            host = new { type = "string" },
            port = new { type = "integer", minimum = 1, maximum = 65535 }
        },
        required = RequiredFields,
        additionalProperties = false
    });

    private sealed record Harness(ToolRegistryService Service, CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeToolRepository : IToolRegistryRepository
    {
        private readonly Dictionary<(string, Guid), McpServerDefinition> _servers = [];
        private readonly Dictionary<(string, Guid), ToolDefinition> _tools = [];
        private readonly Dictionary<(string, Guid, Guid), EngagementToolAllowlist> _allowlists = [];

        public Task<McpServerDefinition?> FindServerAsync(
            string tenantId, Guid serverId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_servers.GetValueOrDefault((tenantId, serverId)));

        public Task<McpServerDefinition?> FindLatestServerAsync(
            string tenantId, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(_servers.Values
                .Where(item => item.TenantId == tenantId && item.Name == name)
                .OrderByDescending(item => item.Version)
                .FirstOrDefault());

        public Task<IReadOnlyList<McpServerDefinition>> ListServersAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<McpServerDefinition>>(
                _servers.Values.Where(item => item.TenantId == tenantId).ToArray());

        public Task AddServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default)
        {
            _servers[(server.TenantId, server.Id)] = server;
            return Task.CompletedTask;
        }

        public Task SaveServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default)
        {
            _servers[(server.TenantId, server.Id)] = server;
            return Task.CompletedTask;
        }

        public Task<ToolDefinition?> FindToolAsync(
            string tenantId, Guid toolId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tools.GetValueOrDefault((tenantId, toolId)));

        public Task<ToolDefinition?> FindLatestToolAsync(
            string tenantId, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(_tools.Values
                .Where(item => item.TenantId == tenantId && item.Name == name)
                .OrderByDescending(item => item.Version)
                .FirstOrDefault());

        public Task<IReadOnlyList<ToolDefinition>> ListToolsAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ToolDefinition>>(
                _tools.Values.Where(item => item.TenantId == tenantId).ToArray());

        public Task AddToolAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
        {
            _tools[(tool.TenantId, tool.Id)] = tool;
            return Task.CompletedTask;
        }

        public Task<EngagementToolAllowlist?> FindAllowlistAsync(
            string tenantId, Guid engagementId, Guid toolId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_allowlists.GetValueOrDefault((tenantId, engagementId, toolId)));

        public Task<IReadOnlyList<EngagementToolAllowlist>> ListAllowlistAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EngagementToolAllowlist>>(
                _allowlists.Values.Where(item => item.TenantId == tenantId && item.EngagementId == engagementId).ToArray());

        public Task UpsertAllowlistAsync(
            EngagementToolAllowlist allowlist, CancellationToken cancellationToken = default)
        {
            _allowlists[(allowlist.TenantId, allowlist.EngagementId, allowlist.ToolId)] = allowlist;
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            Entries.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId, Entries.Count, draft.EngagementId, draft.ActorId, draft.ActorCategory,
                draft.Action, draft.OccurredAtUtc, draft.CorrelationId, draft.Outcome,
                draft.Reason, AuditHashChain.GenesisHash));
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}