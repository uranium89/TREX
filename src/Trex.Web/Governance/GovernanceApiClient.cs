using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using Trex.Application.Agent;
using Trex.Application.Chat;
using Trex.Application.Credentials;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Graph;
using Trex.Application.Identity;
using Trex.Application.Llm;
using Trex.Application.Registry;
using Trex.Application.Reporting;
using Trex.Application.SystemSettings;
using Trex.Application.Tools;
using Trex.Application.Workspace;

namespace Trex.Web.Governance;

/// <summary>
/// Typed client for the governance API. Identity is supplied by the server-side host
/// configuration until OIDC (#37) lands; no sensitive values are written to browser storage.
/// </summary>
public sealed class GovernanceApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;

    public GovernanceApiClient(HttpClient http, IConfiguration configuration)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentNullException.ThrowIfNull(configuration);

        TenantId = configuration.GetValue("Trex:TenantId", "default") ?? "default";
        ActorId = configuration.GetValue("Trex:WebActorId", "web-operator") ?? "web-operator";
        _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", TenantId);
        _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", ActorId);
    }

    public string TenantId { get; }

    public string ActorId { get; }

    public async Task<IReadOnlyList<EngagementListItem>> ListEngagementsAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<EngagementListItem>>("/api/governance/engagements", cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<GlobalSearchResultItem>> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        var encoded = Uri.EscapeDataString(query ?? string.Empty);
        var response = await GetAsync<GlobalSearchResponse>(
            $"/api/governance/search?q={encoded}", cancellationToken).ConfigureAwait(false);
        return response.Items;
    }

    public Task<PendingApprovalCount> GetPendingApprovalCountAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<PendingApprovalCount>(
            "/api/governance/approvals/pending-count", cancellationToken);

    public Task<DashboardSummaryView> GetDashboardAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<DashboardSummaryView>("/api/governance/dashboard", cancellationToken);

    public async Task<EngagementWorkspacePage> ListEngagementWorkspaceAsync(
        EngagementListQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var path = $"/api/governance/engagements?archived={(query.Archived ? "true" : "false")}"
            + $"&page={query.Page}&pageSize={query.PageSize}";
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            path += $"&q={Uri.EscapeDataString(query.Q)}";
        }

        if (query.Status is { } status)
        {
            path += $"&status={status}";
        }

        if (query.CategoryId is { } categoryId)
        {
            path += $"&categoryId={categoryId:D}";
        }

        return await GetAsync<EngagementWorkspacePage>(path, cancellationToken).ConfigureAwait(false);
    }

    public Task<EngagementWorkspaceRow> CreateWorkspaceEngagementAsync(
        CreateWorkspaceEngagementRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<EngagementWorkspaceRow>(
            HttpMethod.Post, "/api/governance/engagements/workspace", request, cancellationToken);

    public Task<EngagementWorkspaceRow> ToggleStarAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<EngagementWorkspaceRow>(
            HttpMethod.Post,
            $"/api/governance/engagements/{id}/star",
            new { },
            cancellationToken);

    public async Task<IReadOnlyList<EngagementCategoryView>> ListCategoriesAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<EngagementCategoryView>>(
            "/api/governance/categories", cancellationToken).ConfigureAwait(false);

    public Task<EngagementCategoryView> CreateCategoryAsync(
        CreateCategoryRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<EngagementCategoryView>(
            HttpMethod.Post, "/api/governance/categories", request, cancellationToken);

    public Task<EngagementCategoryView> UpdateCategoryAsync(
        Guid categoryId,
        CreateCategoryRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<EngagementCategoryView>(
            HttpMethod.Put,
            $"/api/governance/categories/{categoryId}",
            request,
            cancellationToken);

    public async Task DeleteCategoryAsync(
        Guid categoryId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/governance/categories/{categoryId}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GovernanceApiException(
                response.StatusCode, "The category could not be deleted.");
        }
    }

    public Task<ConcurrencySettingsView> GetConcurrencyAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<ConcurrencySettingsView>(
            "/api/governance/settings/concurrency", cancellationToken);

    public Task<ConcurrencySettingsView> SetConcurrencyAsync(
        int maxConcurrentWorkers,
        CancellationToken cancellationToken = default) =>
        SendAsync<ConcurrencySettingsView>(
            HttpMethod.Put,
            "/api/governance/settings/concurrency",
            new ConcurrencySettingsView(maxConcurrentWorkers),
            cancellationToken);

    public async Task<IReadOnlyList<EngagementArchiveSummary>> ListArchivesAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<EngagementArchiveSummary>>(
            "/api/governance/archives", cancellationToken).ConfigureAwait(false);

    public Task<EngagementArchiveSummary> ArchiveEngagementAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<EngagementArchiveSummary>(
            HttpMethod.Post,
            $"/api/governance/engagements/{id}/archive",
            new { },
            cancellationToken);

    public Task<ArchiveRestoreResponse> RestoreArchiveAsync(
        Guid archiveId,
        CancellationToken cancellationToken = default) =>
        SendAsync<ArchiveRestoreResponse>(
            HttpMethod.Post,
            $"/api/governance/archives/{archiveId}/restore",
            new { },
            cancellationToken);

    public Task<EngagementDetailView?> GetEngagementAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<EngagementDetailView?>($"/api/governance/engagements/{id}", cancellationToken);

    public Task<EngagementListItem> CreateEngagementAsync(
        CreateEngagementRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<EngagementListItem>(
            HttpMethod.Post, "/api/governance/engagements", request, cancellationToken);

    public Task<EngagementListItem> TransitionAsync(
        Guid id,
        string action,
        TransitionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<EngagementListItem>(
            HttpMethod.Post,
            $"/api/governance/engagements/{id}/{action}",
            request,
            cancellationToken);

    public async Task<IReadOnlyList<RoeSummary>> ListRoeAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<RoeSummary>>(
            $"/api/governance/engagements/{id}/roe", cancellationToken).ConfigureAwait(false);

    public Task<RoeSummary> CreateRoeAsync(
        Guid id,
        CreateRoeRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<RoeSummary>(
            HttpMethod.Post, $"/api/governance/engagements/{id}/roe", request, cancellationToken);

    public Task<RoeSummary> ApproveRoeAsync(
        Guid id,
        int version,
        CancellationToken cancellationToken = default) =>
        SendAsync<RoeSummary>(
            HttpMethod.Post,
            $"/api/governance/engagements/{id}/roe/{version}/approve",
            new { },
            cancellationToken);

    public Task<ActionPolicySummary?> GetPolicyAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<ActionPolicySummary?>(
            $"/api/governance/engagements/{id}/policy", cancellationToken);

    public Task<ActionPolicySummary> ConfigurePolicyAsync(
        Guid id,
        ConfigureActionPolicyRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ActionPolicySummary>(
            HttpMethod.Put, $"/api/governance/engagements/{id}/policy", request, cancellationToken);

    public async Task<IReadOnlyList<ApprovalSummary>> ListApprovalsAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<ApprovalSummary>>(
            $"/api/governance/engagements/{id}/approvals", cancellationToken).ConfigureAwait(false);

    public Task<ApprovalSummary> CreateApprovalAsync(
        Guid id,
        CreateApprovalRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ApprovalSummary>(
            HttpMethod.Post, $"/api/governance/engagements/{id}/approvals", request, cancellationToken);

    public Task<ApprovalSummary> ApproveApprovalAsync(
        Guid approvalId,
        DecisionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ApprovalSummary>(
            HttpMethod.Post,
            $"/api/governance/approvals/{approvalId}/approve",
            request,
            cancellationToken);

    public Task<ApprovalSummary> DenyApprovalAsync(
        Guid approvalId,
        DecisionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ApprovalSummary>(
            HttpMethod.Post,
            $"/api/governance/approvals/{approvalId}/deny",
            request,
            cancellationToken);

    public Task<StopSummary> StopEngagementAsync(
        Guid id,
        StopRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<StopSummary>(
            HttpMethod.Post, $"/api/governance/engagements/{id}/stop", request, cancellationToken);

    public Task<StopSummary> ClearEngagementStopAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<StopSummary>(
            HttpMethod.Post, $"/api/governance/engagements/{id}/clear-stop", new { }, cancellationToken);

    public Task<StopSummary> StopGlobalAsync(
        StopRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<StopSummary>(
            HttpMethod.Post, "/api/governance/stop/global", request, cancellationToken);

    public Task<StopSummary> ClearGlobalStopAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync<StopSummary>(
            HttpMethod.Post, "/api/governance/clear-global-stop", new { }, cancellationToken);

    public async Task<IReadOnlyList<AuditEntryView>> ListAuditAsync(
        Guid id,
        int limit = 50,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<AuditEntryView>>(
            $"/api/governance/engagements/{id}/audit?limit={limit}", cancellationToken).ConfigureAwait(false);

    public Task<ScopeDecisionView> EvaluateScopeAsync(
        Guid id,
        ScopeEvaluationRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ScopeDecisionView>(
            HttpMethod.Post,
            $"/api/governance/engagements/{id}/scope/evaluate",
            request,
            cancellationToken);

    public Task<GraphView> GetGraphAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<GraphView>($"/api/governance/engagements/{id}/graph", cancellationToken);

    public Task<CoverageReport> GetCoverageAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<CoverageReport>($"/api/governance/engagements/{id}/coverage", cancellationToken);

    public async Task<IReadOnlyList<IntentView>> ListIntentsAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<IntentView>>(
            $"/api/governance/engagements/{id}/intents", cancellationToken).ConfigureAwait(false);

    public Task<TracePage> ListTracesAsync(
        Guid id,
        int limit = 20,
        CancellationToken cancellationToken = default) =>
        GetAsync<TracePage>(
            $"/api/governance/engagements/{id}/traces?limit={limit}", cancellationToken);

    public Task<TraceDetail> GetTraceAsync(
        Guid engagementId,
        Guid traceId,
        CancellationToken cancellationToken = default) =>
        GetAsync<TraceDetail>(
            $"/api/governance/engagements/{engagementId}/traces/{traceId}", cancellationToken);

    public async Task<IReadOnlyList<TemplateListItem>> ListTemplatesAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<TemplateListItem>>(
            "/api/governance/templates", cancellationToken).ConfigureAwait(false);

    public Task<BroadcastPage> GetBroadcastAsync(
        Guid id,
        string? cursor = null,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        var path = $"/api/governance/engagements/{id}/broadcast?limit={limit}";
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            path += $"&after={Uri.EscapeDataString(cursor)}";
        }

        return GetAsync<BroadcastPage>(path, cancellationToken);
    }

    public async Task<IReadOnlyList<LlmProfileView>> ListLlmProfilesAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<LlmProfileView>>(
            "/api/system/llm/profiles", cancellationToken).ConfigureAwait(false);

    public Task<LlmProfileView> CreateLlmProfileAsync(
        CreateLlmProfileRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<LlmProfileView>(
            HttpMethod.Post, "/api/system/llm/profiles", request, cancellationToken);

    public Task<LlmProfileView> ActivateLlmProfileAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<LlmProfileView>(
            HttpMethod.Post,
            $"/api/system/llm/profiles/{id}/activate",
            new { },
            cancellationToken);

    public async Task DeleteLlmProfileAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/system/llm/profiles/{id}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GovernanceApiException(response.StatusCode, "The profile could not be deleted.");
        }
    }

    public Task<LlmRetryPolicyView> GetLlmRetryPolicyAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<LlmRetryPolicyView>("/api/system/llm/retry-policy", cancellationToken);

    public Task<LlmRetryPolicyView> SetLlmRetryPolicyAsync(
        LlmRetryPolicyView policy,
        CancellationToken cancellationToken = default) =>
        SendAsync<LlmRetryPolicyView>(
            HttpMethod.Put, "/api/system/llm/retry-policy", policy, cancellationToken);

    public async Task<IReadOnlyList<SystemLogEntry>> GetSystemLogsAsync(
        long afterSeq = 0,
        string? level = null,
        string? query = null,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        var path = $"/api/system/logs?afterSeq={afterSeq}&limit={limit}";
        if (!string.IsNullOrWhiteSpace(level))
        {
            path += $"&level={Uri.EscapeDataString(level)}";
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            path += $"&q={Uri.EscapeDataString(query)}";
        }

        return await GetAsync<List<SystemLogEntry>>(path, cancellationToken).ConfigureAwait(false);
    }

    public Task<SystemSettingsView> GetSystemSettingsAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<SystemSettingsView>("/api/system/settings", cancellationToken);

    public Task<SystemSettingsView> SetSystemSettingsAsync(
        UpdateSystemSettingsRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<SystemSettingsView>(
            HttpMethod.Put, "/api/system/settings", request, cancellationToken);

    public Task<SsrfCheckResult> CheckSsrfAsync(
        string url,
        CancellationToken cancellationToken = default) =>
        SendAsync<SsrfCheckResult>(
            HttpMethod.Post,
            "/api/system/settings/ssrf-check",
            new SsrfCheckRequest(url),
            cancellationToken);

    public async Task<IReadOnlyList<NotificationChannelView>> ListNotificationChannelsAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<NotificationChannelView>>(
            "/api/system/notifications/channels", cancellationToken).ConfigureAwait(false);

    public Task<NotificationTestResult> TestNotificationChannelAsync(
        string kind,
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<NotificationTestResult>(
            HttpMethod.Post,
            $"/api/system/notifications/{Uri.EscapeDataString(kind)}/{id:D}/test",
            new { },
            cancellationToken);

    public async Task<IReadOnlyList<AccountListItem>> ListAccountsAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<AccountListItem>>(
            "/api/identity/accounts", cancellationToken).ConfigureAwait(false);

    public Task<AccountListItem> CreateAccountAdminAsync(
        CreateAccountRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AccountListItem>(
            HttpMethod.Post, "/api/identity/accounts", request, cancellationToken);

    public Task<AccountListItem> UpdateAccountRolesAsync(
        Guid id,
        UpdateAccountRolesRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AccountListItem>(
            HttpMethod.Put, $"/api/identity/accounts/{id}/roles", request, cancellationToken);

    public Task<AccountListItem> SetAccountEnabledAsync(
        Guid id,
        bool enabled,
        CancellationToken cancellationToken = default) =>
        SendAsync<AccountListItem>(
            HttpMethod.Post,
            $"/api/identity/accounts/{id}/{(enabled ? "enable" : "disable")}",
            new { },
            cancellationToken);

    public Task<AccountListItem> UnlockAccountAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<AccountListItem>(
            HttpMethod.Post, $"/api/identity/accounts/{id}/unlock", new { }, cancellationToken);

    public Task<IssuedResetTokenView> IssueAccountResetTokenAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<IssuedResetTokenView>(
            HttpMethod.Post,
            $"/api/identity/accounts/{id}/reset-token",
            new { },
            cancellationToken);

    public async Task<int> RevokeAccountSessionsAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        (await SendAsync<RevokedSessionsResponse>(
            HttpMethod.Post,
            $"/api/identity/accounts/{id}/revoke-sessions",
            new { },
            cancellationToken).ConfigureAwait(false)).Revoked;

    public async Task<IReadOnlyList<ApiKeySummary>> ListAgentKeysAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<ApiKeySummary>>(
            "/api/identity/agent-keys", cancellationToken).ConfigureAwait(false);

    public Task<ApiKeyCreated> CreateAgentKeyAsync(
        CreateAgentKeyRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ApiKeyCreated>(
            HttpMethod.Post, "/api/identity/agent-keys", request, cancellationToken);

    public Task<ApiKeyCreated> RotateAgentKeyAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync<ApiKeyCreated>(
            HttpMethod.Post, $"/api/identity/agent-keys/{id}/rotate", new { }, cancellationToken);

    public async Task RevokeAgentKeyAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync(
            $"/api/identity/agent-keys/{id}/revoke", null, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }
    }

    public async Task<IReadOnlyList<AgentDefinitionView>> ListAgentsAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<AgentDefinitionView>>(
            "/api/system/agents", cancellationToken).ConfigureAwait(false);

    public Task<AgentDefinitionView> CreateAgentAsync(
        CreateAgentDefinitionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AgentDefinitionView>(
            HttpMethod.Post, "/api/system/agents", request, cancellationToken);

    public Task<AgentDefinitionView> UpdateAgentAsync(
        Guid id,
        CreateAgentDefinitionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AgentDefinitionView>(
            HttpMethod.Put, $"/api/system/agents/{id}", request, cancellationToken);

    public async Task DeleteAgentAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/system/agents/{id}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }
    }

    public async Task<IReadOnlyList<SkillDefinitionView>> ListSkillsAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<SkillDefinitionView>>(
            "/api/system/skills", cancellationToken).ConfigureAwait(false);

    public Task<SkillDefinitionView> CreateSkillAsync(
        CreateSkillDefinitionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<SkillDefinitionView>(
            HttpMethod.Post, "/api/system/skills", request, cancellationToken);

    public Task<SkillDefinitionView> UpdateSkillAsync(
        Guid id,
        CreateSkillDefinitionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<SkillDefinitionView>(
            HttpMethod.Put, $"/api/system/skills/{id}", request, cancellationToken);

    public async Task DeleteSkillAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/system/skills/{id}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GovernanceApiException(response.StatusCode, "The skill could not be deleted.");
        }
    }

    public async Task<IReadOnlyList<McpServerView>> ListMcpServersAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<McpServerView>>(
            "/api/system/mcp", cancellationToken).ConfigureAwait(false);

    public Task<McpServerView> RegisterMcpServerAsync(
        RegisterMcpServerRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<McpServerView>(
            HttpMethod.Post, "/api/system/mcp", request, cancellationToken);

    public async Task<McpServerView> SetMcpEnabledAsync(
        Guid id,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsync(
            $"/api/system/mcp/{id}?enabled={(enabled ? "true" : "false")}",
            null,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }

        return (await response.Content.ReadFromJsonAsync<McpServerView>(
            JsonOptions, cancellationToken).ConfigureAwait(false))!;
    }

    public async Task DeleteMcpServerAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/system/mcp/{id}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GovernanceApiException(response.StatusCode, "The MCP server could not be deleted.");
        }
    }

    public async Task<IReadOnlyList<string>> ProbeMcpServerAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await GetAsync<List<ProbeTool>>(
            $"/api/system/mcp/{id}/probe", cancellationToken).ConfigureAwait(false);
        return result.Select(tool => tool.Name).ToArray();
    }

    public Task<SystemToolsView> GetSystemToolsAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<SystemToolsView>("/api/system/tools", cancellationToken);

    public Task<CustomToolView> RegisterCustomToolAsync(
        RegisterCustomToolRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<CustomToolView>(
            HttpMethod.Post, "/api/system/tools/custom", request, cancellationToken);

    public async Task<CustomToolView> SetToolEnabledAsync(
        Guid id,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsync(
            $"/api/system/tools/custom/{id}?enabled={(enabled ? "true" : "false")}",
            null,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }

        return (await response.Content.ReadFromJsonAsync<CustomToolView>(
            JsonOptions, cancellationToken).ConfigureAwait(false))!;
    }

    public async Task DeleteCustomToolAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/system/tools/custom/{id}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GovernanceApiException(response.StatusCode, "The tool could not be deleted.");
        }
    }

    public async Task<ToolExecutionPage> ListToolExecutionsAsync(
        ToolExecutionQuery query,
        CancellationToken cancellationToken = default)
    {
        var path = $"/api/tools/executions?page={query.Page}&pageSize={query.PageSize}";
        if (query.EngagementId is { } engagementId)
        {
            path += $"&engagementId={engagementId:D}";
        }

        if (!string.IsNullOrWhiteSpace(query.Tool))
        {
            path += $"&tool={Uri.EscapeDataString(query.Tool)}";
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            path += $"&status={Uri.EscapeDataString(query.Status)}";
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            path += $"&q={Uri.EscapeDataString(query.Q)}";
        }

        return await GetAsync<ToolExecutionPage>(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WorkspaceEntry>> ListWorkspaceAsync(
        Guid engagementId,
        string? path = null,
        CancellationToken cancellationToken = default)
    {
        var query = string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : $"?path={Uri.EscapeDataString(path)}";
        return await GetAsync<List<WorkspaceEntry>>(
            $"/api/engagements/{engagementId:D}/workspace/files{query}", cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<WorkspacePreview> PreviewWorkspaceAsync(
        Guid engagementId,
        string path,
        CancellationToken cancellationToken = default) =>
        GetAsync<WorkspacePreview>(
            $"/api/engagements/{engagementId:D}/workspace/preview?path={Uri.EscapeDataString(path)}",
            cancellationToken);

    public async Task<IReadOnlyList<SharedBrowserSessionView>> ListBrowserSessionsAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<SharedBrowserSessionView>>(
            "/api/browser/sessions", cancellationToken).ConfigureAwait(false);

    public Task<SharedBrowserStatusView> GetBrowserStatusAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<SharedBrowserStatusView>("/api/browser/status", cancellationToken);

    public Task<SharedBrowserLock> TakeoverBrowserAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default) =>
        SendAsync<SharedBrowserLock>(
            HttpMethod.Post,
            $"/api/browser/sessions/{sessionId}/takeover",
            new { },
            cancellationToken);

    public async Task HandbackBrowserAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"/api/browser/sessions/{sessionId}/handback",
            new { },
            JsonOptions,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }
    }

    public async Task<IReadOnlyList<ChatConversationSummary>> ListChatConversationsAsync(
        string? agentId = null,
        CancellationToken cancellationToken = default)
    {
        var path = "/api/chat/conversations";
        if (!string.IsNullOrWhiteSpace(agentId))
        {
            path += $"?agentId={Uri.EscapeDataString(agentId)}";
        }

        return await GetAsync<List<ChatConversationSummary>>(path, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<ChatConversationSummary> CreateChatConversationAsync(
        CreateChatConversationRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ChatConversationSummary>(
            HttpMethod.Post, "/api/chat/conversations", request, cancellationToken);

    public Task<ChatConversationDetail> GetChatConversationAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<ChatConversationDetail>(
            $"/api/chat/conversations/{id}", cancellationToken);

    public Task<ChatConversationDetail> SendChatMessageAsync(
        Guid id,
        SendChatMessageRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<ChatConversationDetail>(
            HttpMethod.Post,
            $"/api/chat/conversations/{id}/messages",
            request,
            cancellationToken);

    public async Task<IReadOnlyList<ChatReferenceItem>> SearchChatReferencesAsync(
        Guid? engagementId,
        string? query,
        CancellationToken cancellationToken = default)
    {
        var path = "/api/chat/references";
        var separator = "?";
        if (engagementId is { } id)
        {
            path += $"{separator}engagementId={id:D}";
            separator = "&";
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            path += $"{separator}q={Uri.EscapeDataString(query)}";
        }

        return await GetAsync<List<ChatReferenceItem>>(path, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<LlmRecordingPage> ListLlmCallsAsync(
        LlmRecordingQuery query,
        CancellationToken cancellationToken = default)
    {
        var path = $"/api/governance/llm/recording?page={query.Page}&pageSize={query.PageSize}";
        if (query.EngagementId is { } engagementId)
        {
            path += $"&engagementId={engagementId:D}";
        }

        if (!string.IsNullOrWhiteSpace(query.WorkerId))
        {
            path += $"&workerId={Uri.EscapeDataString(query.WorkerId)}";
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            path += $"&q={Uri.EscapeDataString(query.Q)}";
        }

        return await GetAsync<LlmRecordingPage>(path, cancellationToken).ConfigureAwait(false);
    }

    public Task<LlmRecordingSummary> GetLlmRecordingSummaryAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<LlmRecordingSummary>(
            "/api/governance/llm/recording/summary", cancellationToken);

    public async Task<ApprovalRecordPage> ListApprovalRecordsAsync(
        ApprovalRecordQuery query,
        CancellationToken cancellationToken = default)
    {
        var path = $"/api/governance/approvals?page={query.Page}&pageSize={query.PageSize}";
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            path += $"&status={Uri.EscapeDataString(query.Status)}";
        }

        if (!string.IsNullOrWhiteSpace(query.DecidedBy))
        {
            path += $"&decidedBy={Uri.EscapeDataString(query.DecidedBy)}";
        }

        return await GetAsync<ApprovalRecordPage>(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<InterceptionRuleView>> ListInterceptionRulesAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<InterceptionRuleView>>(
            "/api/governance/interception-rules", cancellationToken).ConfigureAwait(false);

    public Task<InterceptionRuleView> CreateInterceptionRuleAsync(
        CreateInterceptionRuleRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<InterceptionRuleView>(
            HttpMethod.Post, "/api/governance/interception-rules", request, cancellationToken);

    public Task<InterceptionRuleView> UpdateInterceptionRuleAsync(
        Guid id,
        CreateInterceptionRuleRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<InterceptionRuleView>(
            HttpMethod.Put, $"/api/governance/interception-rules/{id}", request, cancellationToken);

    public async Task DeleteInterceptionRuleAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/governance/interception-rules/{id}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GovernanceApiException(response.StatusCode, "The rule could not be deleted.");
        }
    }

    public Task<InterceptionRuleTestResult> TestInterceptionRuleAsync(
        InterceptionRuleTestRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<InterceptionRuleTestResult>(
            HttpMethod.Post, "/api/governance/interception-rules/test", request, cancellationToken);

    public async Task<IReadOnlyList<AssetInterceptionRuleView>> ListAssetInterceptionAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<AssetInterceptionRuleView>>(
            "/api/governance/asset-interception", cancellationToken).ConfigureAwait(false);

    public Task<AssetInterceptionRuleView> CreateAssetInterceptionAsync(
        CreateAssetInterceptionRuleRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AssetInterceptionRuleView>(
            HttpMethod.Post, "/api/governance/asset-interception", request, cancellationToken);

    public async Task DeleteAssetInterceptionAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"/api/governance/asset-interception/{id}", cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new GovernanceApiException(response.StatusCode, "The rule could not be deleted.");
        }
    }

    public Task<AssetSyncPreviewResult> PreviewAssetSyncAsync(
        AssetSyncPreviewRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AssetSyncPreviewResult>(
            HttpMethod.Post, "/api/assets/sync/preview", request, cancellationToken);

    public Task<AssetSyncPreviewResult> ImportAssetSyncAsync(
        IReadOnlyList<AssetSyncItem> items,
        CancellationToken cancellationToken = default) =>
        SendAsync<AssetSyncPreviewResult>(
            HttpMethod.Post,
            "/api/assets/sync/import",
            new AssetSyncImportRequest(items),
            cancellationToken);

    public Task<AssetSyncStageResult> StageAssetSyncAsync(
        AssetSyncStageRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AssetSyncStageResult>(
            HttpMethod.Post, "/api/assets/sync/stage-roe", request, cancellationToken);

    public async Task<IReadOnlyList<AssetSyncHistoryItem>> GetAssetSyncHistoryAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<AssetSyncHistoryItem>>(
            "/api/assets/sync/history", cancellationToken).ConfigureAwait(false);

    public async Task<AssetSearchPage> SearchAssetsAsync(
        string? dsl,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var path = $"/api/governance/assets?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(dsl))
        {
            path += $"&q={Uri.EscapeDataString(dsl)}";
        }

        return await GetAsync<AssetSearchPage>(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TestAssetView>> GetTestAssetsAsync(
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<TestAssetView>>(
            $"/api/governance/engagements/{engagementId}/test-assets", cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<EngagementRetestItem>> GetEngagementRetestsAsync(
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<EngagementRetestItem>>(
            $"/api/governance/engagements/{engagementId}/retests", cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<CredentialListItem>> ListCredentialsAsync(
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<CredentialListItem>>(
            $"/api/governance/engagements/{engagementId}/credentials", cancellationToken)
            .ConfigureAwait(false);

    public Task<CredentialListItem> StoreCredentialAsync(
        Guid engagementId,
        StoreCredentialRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<CredentialListItem>(
            HttpMethod.Post,
            $"/api/governance/engagements/{engagementId}/credentials",
            request with { EngagementId = engagementId },
            cancellationToken);

    public async Task<string> RevealCredentialAsync(
        Guid credentialId,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync<RevealResponse>(
            HttpMethod.Post,
            $"/api/governance/credentials/{credentialId}/reveal",
            new { },
            cancellationToken).ConfigureAwait(false);
        return response.Secret;
    }

    public async Task<IReadOnlyList<ApprovalSummary>> GetApprovalHistoryAsync(
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<ApprovalSummary>>(
            $"/api/governance/engagements/{engagementId}/approvals/history", cancellationToken)
            .ConfigureAwait(false);

    public async Task<TrafficFlowPage> ListTrafficAsync(
        TrafficFlowQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var path = $"/api/traffic?page={query.Page}&pageSize={query.PageSize}";
        if (query.EngagementId is { } engagementId)
        {
            path += $"&engagementId={engagementId:D}";
        }

        foreach (var (name, value) in new[]
        {
            ("host", query.Host),
            ("method", query.Method),
            ("path", query.Path),
            ("bodyKeyword", query.BodyKeyword),
            ("statusClass", query.StatusClass)
        })
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                path += $"&{name}={Uri.EscapeDataString(value)}";
            }
        }

        if (query.Status is { } status)
        {
            path += $"&status={status}";
        }

        if (query.MinBytes is { } min)
        {
            path += $"&minBytes={min}";
        }

        if (query.MaxBytes is { } max)
        {
            path += $"&maxBytes={max}";
        }

        return await GetAsync<TrafficFlowPage>(path, cancellationToken).ConfigureAwait(false);
    }

    public Task<TrafficStatusView> GetTrafficStatusAsync(
        CancellationToken cancellationToken = default) =>
        GetAsync<TrafficStatusView>("/api/traffic/status", cancellationToken);

    public Task<TrafficDetailView> GetTrafficDetailAsync(
        Guid flowId,
        bool raw = false,
        CancellationToken cancellationToken = default) =>
        GetAsync<TrafficDetailView>(
            $"/api/traffic/{flowId}?raw={(raw ? "true" : "false")}", cancellationToken);

    public async Task<int> IngestTrafficAsync(
        TrafficIngestRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync<IngestResponse>(
            HttpMethod.Post, "/api/traffic/ingest", request, cancellationToken)
            .ConfigureAwait(false);
        return response.Accepted;
    }

    public Task LinkTrafficToFindingAsync(
        LinkTrafficToFindingRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<LinkResponse>(
            HttpMethod.Post, "/api/traffic/link-finding", request, cancellationToken);

    public async Task<int> DeleteTrafficHostAsync(
        string host,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync(
            $"/api/traffic?host={Uri.EscapeDataString(host)}", cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }

        return (await response.Content.ReadFromJsonAsync<DeleteResponse>(
            JsonOptions, cancellationToken).ConfigureAwait(false))?.Deleted ?? 0;
    }

    public async Task<int> PurgeTrafficAsync(CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync("/api/traffic/purge", cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }

        return (await response.Content.ReadFromJsonAsync<DeleteResponse>(
            JsonOptions, cancellationToken).ConfigureAwait(false))?.Deleted ?? 0;
    }

    public async Task<FindingPage> ListFindingsAsync(
        FindingSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var path = $"/api/governance/findings?page={query.Page}&pageSize={query.PageSize}";
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            path += $"&q={Uri.EscapeDataString(query.Q)}";
        }

        if (query.EngagementId is { } engagementId)
        {
            path += $"&engagementId={engagementId:D}";
        }

        if (query.Status is { } status)
        {
            path += $"&status={status}";
        }

        if (!string.IsNullOrWhiteSpace(query.Severity))
        {
            path += $"&severity={Uri.EscapeDataString(query.Severity)}";
        }

        return await GetAsync<FindingPage>(path, cancellationToken).ConfigureAwait(false);
    }

    public Task<FindingDetailView> GetFindingAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<FindingDetailView>(
            $"/api/governance/findings/{id}", cancellationToken);

    public Task<FindingListItem> CreateFindingAsync(
        Guid engagementId,
        CreateFindingRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FindingListItem>(
            HttpMethod.Post,
            $"/api/governance/engagements/{engagementId}/findings",
            request,
            cancellationToken);

    public Task<FindingListItem> ReviewFindingSeverityAsync(
        Guid findingId,
        ReviewFindingSeverityRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FindingListItem>(
            HttpMethod.Post,
            $"/api/governance/findings/{findingId}/severity",
            request,
            cancellationToken);

    public Task<FindingListItem> VerifyFindingAsync(
        Guid findingId,
        VerifyFindingRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FindingListItem>(
            HttpMethod.Post,
            $"/api/governance/findings/{findingId}/verify",
            request,
            cancellationToken);

    public async Task<IReadOnlyList<FindingTransitionView>> ListFindingTransitionsAsync(
        Guid findingId,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<FindingTransitionView>>(
            $"/api/governance/findings/{findingId}/transitions", cancellationToken)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<FindingRetestView>> ListFindingRetestsAsync(
        Guid findingId,
        CancellationToken cancellationToken = default) =>
        await GetAsync<List<FindingRetestView>>(
            $"/api/governance/findings/{findingId}/retests", cancellationToken)
            .ConfigureAwait(false);

    public Task<FindingRetestView> CreateFindingRetestAsync(
        Guid findingId,
        CreateFindingRetestRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FindingRetestView>(
            HttpMethod.Post,
            $"/api/governance/findings/{findingId}/retests",
            request,
            cancellationToken);

    public Task<SessionStreamView> GetSessionsAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<SessionStreamView>(
            $"/api/governance/engagements/{id}/sessions", cancellationToken);

    public Task<ReportModel> GetReportPreviewAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        GetAsync<ReportModel>(
            $"/api/governance/engagements/{id}/reports/preview", cancellationToken);

    public async Task<ReportDownload> DownloadReportAsync(
        Guid id,
        string format,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"/api/governance/engagements/{id}/reports/download?format={Uri.EscapeDataString(format)}",
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"trex-report-{id:D}.{format}";
        return new ReportDownload(
            content,
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
            fileName);
    }

    public async Task<ReportDownload> DownloadFindingsExportAsync(
        Guid id,
        string format,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"/api/export/findings/{id}?format={Uri.EscapeDataString(format)}",
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"trex-findings-{id:D}.{format}";
        return new ReportDownload(
            content,
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
            fileName);
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string path,
        object body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var detail = await ReadProblemDetailAsync(response, cancellationToken).ConfigureAwait(false);
            throw new GovernanceApiException(response.StatusCode, detail);
        }

        var value = await response.Content
            .ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return value ?? throw new GovernanceApiException(
            response.StatusCode,
            "The API returned an empty response.");
    }

    private static async Task<string> ReadProblemDetailAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content
                .ReadFromJsonAsync<ProblemDetail>(JsonOptions, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(problem?.Detail))
            {
                return problem.Detail;
            }

            if (!string.IsNullOrWhiteSpace(problem?.Title))
            {
                return problem.Title;
            }
        }
        catch (JsonException)
        {
            // Fall through to the generic message.
        }

        return $"The API request failed with status {(int)response.StatusCode}.";
    }

    private sealed record ProblemDetail(string? Title, string? Detail);
}

public sealed record RevokedSessionsResponse(int Revoked);

public sealed record ProbeTool(string Name, string Description);

public sealed record RevealResponse(string Secret);

public sealed record IngestResponse(int Accepted);

public sealed record LinkResponse(Guid EvidenceId, Guid FindingId, int LinkedFlows);

public sealed record DeleteResponse(int Deleted);

public sealed record ReportDownload(byte[] Content, string ContentType, string FileName);

/// <summary>Raised for a non-success governance API response.</summary>
public sealed class GovernanceApiException(HttpStatusCode statusCode, string detail) : Exception(detail)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}