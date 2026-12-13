using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;

namespace Trex.Application.Mcp.Tools;

/// <summary>
/// Base for governed MCP tools. Enforces the tool's capability before running; the strict JSON
/// Schema is validated by <see cref="McpToolSet"/> before invocation.
/// </summary>
public abstract class McpGovernedToolBase : IMcpTool
{
    public abstract string Name { get; }

    public abstract string Description { get; }

    public abstract JsonElement InputSchema { get; }

    protected abstract Capability RequiredCapability { get; }

    public Task<CallToolResult> InvokeAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken = default) =>
        context.Capabilities.Contains(RequiredCapability)
            ? InvokeCoreAsync(context, arguments, cancellationToken)
            : Task.FromResult(McpResult.Error("Not authorized."));

    protected abstract Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken);

    protected static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    protected static string? ReadOptionalString(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    protected static Guid? ReadOptionalGuid(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out var element)
            && element.ValueKind == JsonValueKind.String
            && Guid.TryParse(element.GetString(), out var guid)
                ? guid
                : null;

    protected static int ReadOptionalInt(JsonElement arguments, string name, int fallback) =>
        arguments.TryGetProperty(name, out var element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out var value)
                ? value
                : fallback;
}

public sealed class ListEngagementsTool(EngagementService engagements) : McpGovernedToolBase
{
    public override string Name => "trex.list_engagements";

    public override string Description => "List engagements in the caller's tenant.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"state":{"type":"string"}},"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var items = (await engagements.ListAsync(context.TenantId, cancellationToken).ConfigureAwait(false))
            .Select(ToListItem);
        var state = ReadOptionalString(arguments, "state");
        if (!string.IsNullOrWhiteSpace(state)
            && Enum.TryParse<EngagementState>(state, ignoreCase: true, out var parsed))
        {
            items = items.Where(item => item.State == parsed);
        }

        return McpResult.Ok(items.ToArray());
    }

    private static EngagementListItem ToListItem(Engagement engagement) => new(
        engagement.Id,
        engagement.Name,
        engagement.State,
        engagement.CreatedAtUtc,
        engagement.UpdatedAtUtc,
        engagement.TemplateId,
        engagement.TemplateVersion);
}

public sealed class GetEngagementTool(EngagementService engagements) : McpGovernedToolBase
{
    public override string Name => "trex.get_engagement";

    public override string Description => "Get a single engagement by id.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"}},"required":["engagementId"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var id = ReadOptionalGuid(arguments, "engagementId");
        if (id is null)
        {
            return McpResult.Error("engagementId must be a UUID.");
        }

        var engagement = await engagements
            .FindAsync(context.TenantId, id.Value, cancellationToken)
            .ConfigureAwait(false);
        if (engagement is null)
        {
            return McpResult.Error("Engagement not found.");
        }

        return McpResult.Ok(new EngagementListItem(
            engagement.Id,
            engagement.Name,
            engagement.State,
            engagement.CreatedAtUtc,
            engagement.UpdatedAtUtc,
            engagement.TemplateId,
            engagement.TemplateVersion));
    }
}

public sealed class ListFindingsTool(IFindingCatalog catalog) : McpGovernedToolBase
{
    public override string Name => "trex.list_findings";

    public override string Description => "List findings, optionally scoped to an engagement.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"}},"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var engagementId = ReadOptionalGuid(arguments, "engagementId");
        var page = await catalog
            .SearchAsync(
                context.TenantId,
                new FindingSearchQuery(EngagementId: engagementId, PageSize: 100),
                cancellationToken)
            .ConfigureAwait(false);
        return McpResult.Ok(page.Items);
    }
}

public sealed class GetFindingTool(IFindingCatalog catalog) : McpGovernedToolBase
{
    public override string Name => "trex.get_finding";

    public override string Description => "Get a single finding by id.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"findingId":{"type":"string"}},"required":["findingId"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var id = ReadOptionalGuid(arguments, "findingId");
        if (id is null)
        {
            return McpResult.Error("findingId must be a UUID.");
        }

        var finding = await catalog
            .FindListItemAsync(context.TenantId, id.Value, cancellationToken)
            .ConfigureAwait(false);
        return finding is null
            ? McpResult.Error("Finding not found.")
            : McpResult.Ok(finding);
    }
}

public sealed class SearchAssetsTool(IGlobalAssetCatalog catalog) : McpGovernedToolBase
{
    public override string Name => "trex.search_assets";

    public override string Description => "Search assets in the caller's tenant.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"query":{"type":"string"}},"required":["query"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var query = ReadOptionalString(arguments, "query") ?? string.Empty;
        var page = await catalog
            .SearchAsync(context.TenantId, new AssetSearchQuery(query, PageSize: 50), cancellationToken)
            .ConfigureAwait(false);
        return McpResult.Ok(page.Items);
    }
}

public sealed class ListApprovalsTool(IGlobalApprovalQuery approvals) : McpGovernedToolBase
{
    public override string Name => "trex.list_approvals";

    public override string Description => "List approval requests in the caller's tenant.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"status":{"type":"string"}},"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var status = ReadOptionalString(arguments, "status");
        var page = await approvals
            .ListAsync(
                context.TenantId,
                new ApprovalRecordQuery(Status: status, PageSize: 50),
                cancellationToken)
            .ConfigureAwait(false);
        return McpResult.Ok(page.Items);
    }
}

public sealed class PendingApprovalsTool(IApprovalRepository approvals) : McpGovernedToolBase
{
    public override string Name => "trex.pending_approvals";

    public override string Description => "Count pending approval requests in the caller's tenant.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{},"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var count = await approvals.CountPendingAsync(context.TenantId, cancellationToken).ConfigureAwait(false);
        return McpResult.Ok(new { pendingCount = count });
    }
}

public sealed class ListAuditTool(AuditService audit) : McpGovernedToolBase
{
    public override string Name => "trex.list_audit";

    public override string Description => "List the tamper-evident audit trail, optionally scoped to an engagement.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"},"limit":{"type":"integer","minimum":1,"maximum":500}},"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ViewAudit;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var engagementId = ReadOptionalString(arguments, "engagementId");
        var limit = ReadOptionalInt(arguments, "limit", 50);
        var entries = await audit
            .ReadAsync(context.TenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        var view = entries
            .OrderByDescending(entry => entry.Sequence)
            .Take(Math.Clamp(limit, 1, 500))
            .Select(ToView)
            .ToArray();
        return McpResult.Ok(view);
    }

    private static AuditEntryView ToView(AuditEntry entry) => new(
        entry.Sequence,
        entry.ActorId,
        entry.ActorCategory.ToString(),
        entry.Action,
        entry.OccurredAtUtc,
        entry.CorrelationId,
        entry.Outcome.ToString(),
        entry.Reason);
}