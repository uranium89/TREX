using System.Text.Json;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Application.Tools;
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
/// <summary>
/// Governed read tool: returns non-secret engagement context (target URL, approved-RoE state,
/// permitted action classes and scope rule count) so an outer agent can plan without ever
/// seeing RoE document hashes, signatures, or credentials.
/// </summary>
public sealed class GetEngagementContextTool(
    EngagementService engagements,
    IEngagementWorkspaceService workspace,
    IRoeRepository roes) : McpGovernedToolBase
{
    public override string Name => "trex.get_engagement_context";

    public override string Description =>
        "Get non-secret operational context for an engagement: target URL, state, whether a "
        + "current approved Rules of Engagement exists, permitted action classes, and scope rule count.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"}},"required":["engagementId"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var engagementId = ReadOptionalGuid(arguments, "engagementId");
        if (engagementId is null)
        {
            return McpResult.Error("engagementId must be a UUID.");
        }

        var engagement = await engagements
            .FindAsync(context.TenantId, engagementId.Value, cancellationToken)
            .ConfigureAwait(false);
        if (engagement is null)
        {
            return McpResult.Error("Engagement not found.");
        }

        var targetUrl = await workspace
            .GetTargetUrlAsync(context.TenantId, engagementId.Value, cancellationToken)
            .ConfigureAwait(false);
        var roe = await roes
            .FindCurrentApprovedAsync(context.TenantId, engagementId.Value, cancellationToken)
            .ConfigureAwait(false);

        return McpResult.Ok(new
        {
            engagementId = engagement.Id,
            name = engagement.Name,
            state = engagement.State.ToString(),
            targetUrl,
            hasApprovedRoe = roe is not null,
            permittedActionClasses = roe is null
                ? []
                : roe.PermittedActionClasses.Select(actionClass => actionClass.ToString()).ToArray(),
            scopeRulesCount = roe is null ? 0 : roe.AllowRules.Count + roe.DenyRules.Count
        });
    }
}

/// <summary>
/// Governed read tool: lists the enabled, version-matched tools allowlisted for one engagement.
/// Only registry metadata is exposed; tool execution still goes through <c>trex.run_tool</c>.
/// </summary>
public sealed class ListEngagementToolsTool(IToolRegistryRepository registry) : McpGovernedToolBase
{
    public override string Name => "trex.list_tools";

    public override string Description =>
        "List the enabled tools allowlisted for an engagement, including their action class and "
        + "target host/port arguments.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"}},"required":["engagementId"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var engagementId = ReadOptionalGuid(arguments, "engagementId");
        if (engagementId is null)
        {
            return McpResult.Error("engagementId must be a UUID.");
        }

        var allowlist = await registry
            .ListAllowlistAsync(context.TenantId, engagementId.Value, cancellationToken)
            .ConfigureAwait(false);
        var tools = new List<object>();
        foreach (var entry in allowlist.Where(item => item.IsEnabled))
        {
            var tool = await registry
                .FindToolAsync(context.TenantId, entry.ToolId, cancellationToken)
                .ConfigureAwait(false);
            if (tool is null || !tool.IsEnabled || tool.Version != entry.ToolVersion)
            {
                continue;
            }

            tools.Add(new
            {
                name = tool.Name,
                description = tool.Description,
                actionClass = tool.ActionClass.ToString(),
                targetHostArgument = tool.TargetHostArgument,
                targetPortArgument = tool.TargetPortArgument,
                parametersSchema = tool.ParametersSchema
            });
        }

        return McpResult.Ok(tools);
    }
}

/// <summary>
/// Governed read tool: pages the redacted traffic captured for one engagement. Only summary
/// fields and a bounded body preview are returned; raw headers, cookies, and credentials never are.
/// </summary>
public sealed class ListTrafficTool(ITrafficFlowRepository traffic) : McpGovernedToolBase
{
    private const int PreviewLength = 200;

    public override string Name => "trex.list_traffic";

    public override string Description =>
        "List redacted HTTP traffic captured for an engagement. Returns method, URL, status, "
        + "timestamp, source, and a bounded preview; never raw headers or credentials.";

    public override JsonElement InputSchema => Schema(
        """{"type":"object","properties":{"engagementId":{"type":"string"},"page":{"type":"integer","minimum":1},"pageSize":{"type":"integer","minimum":1,"maximum":50}},"required":["engagementId"],"additionalProperties":false}""");

    protected override Capability RequiredCapability => Capability.ReadEvidence;

    protected override async Task<CallToolResult> InvokeCoreAsync(
        McpRequestContext context,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var engagementId = ReadOptionalGuid(arguments, "engagementId");
        if (engagementId is null)
        {
            return McpResult.Error("engagementId must be a UUID.");
        }

        var page = Math.Max(1, ReadOptionalInt(arguments, "page", 1));
        var pageSize = Math.Clamp(ReadOptionalInt(arguments, "pageSize", 20), 1, 50);
        var result = await traffic
            .SearchAsync(
                context.TenantId,
                new TrafficFlowQuery(
                    EngagementId: engagementId.Value,
                    Page: page,
                    PageSize: pageSize),
                cancellationToken)
            .ConfigureAwait(false);

        return McpResult.Ok(new
        {
            total = result.Total,
            page = result.Page,
            pageSize = result.PageSize,
            items = result.Items.Select(flow => new
            {
                id = flow.Id,
                method = flow.Method,
                url = flow.Url,
                statusCode = flow.StatusCode,
                recordedAtUtc = flow.TimestampUtc,
                source = flow.Source,
                preview = Preview(flow.RedactedResponseBodyPreview)
            }).ToArray()
        });
    }

    private static string Preview(string value) =>
        value.Length <= PreviewLength ? value : value[..PreviewLength];
}