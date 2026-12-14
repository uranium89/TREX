using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Infrastructure.Agent;
using Trex.Infrastructure.Archive;
using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Chat;
using Trex.Infrastructure.Engagements;
using Trex.Infrastructure.Evidence;
using Trex.Infrastructure.Findings;
using Trex.Infrastructure.Governance;
using Trex.Infrastructure.Graph;
using Trex.Infrastructure.Identity;
using Trex.Infrastructure.Integrations;
using Trex.Infrastructure.Integrations.Siem;
using Trex.Infrastructure.Integrations.Webhooks;
using Trex.Infrastructure.Llm;
using Trex.Infrastructure.Registry;
using Trex.Infrastructure.Retention;
using Trex.Infrastructure.Security;
using Trex.Infrastructure.Tools;

namespace Trex.Infrastructure.Persistence;

/// <summary>
/// Baseline persistence context. Product aggregates and tenant query filters are added in
/// later milestones; see docs/adr/0002-persistence-baseline.md.
/// </summary>
public sealed class TrexDbContext : DbContext
{
    private readonly ITenantContext? _tenantContext;

    public TrexDbContext(
        DbContextOptions<TrexDbContext> options,
        ITenantContext? tenantContext = null)
        : base(options)
    {
        _tenantContext = tenantContext;
    }

    /// <summary>
    /// Live tenant for query filters. The property is read on every query rather than
    /// captured once, because the EF model (and therefore the filter expression) is cached
    /// process-wide while the ambient tenant changes per request.
    /// </summary>
    public string? CurrentTenantId => _tenantContext?.TenantId ?? TenantFilterState.TenantId;

    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    public DbSet<AuditEntryRecord> AuditEntries => Set<AuditEntryRecord>();

    public DbSet<EngagementRecord> Engagements => Set<EngagementRecord>();

    public DbSet<EngagementMetadataRecord> EngagementMetadata => Set<EngagementMetadataRecord>();

    public DbSet<EngagementCategoryRecord> EngagementCategories => Set<EngagementCategoryRecord>();

    public DbSet<RulesOfEngagementRecord> RoeVersions => Set<RulesOfEngagementRecord>();

    public DbSet<ActionPolicyRecord> ActionPolicies => Set<ActionPolicyRecord>();

    public DbSet<ApprovalRequestRecord> ApprovalRequests => Set<ApprovalRequestRecord>();

    public DbSet<StopStateRecord> StopStates => Set<StopStateRecord>();

    public DbSet<EngagementTemplateRecord> EngagementTemplates => Set<EngagementTemplateRecord>();

    public DbSet<LlmProviderSelectionRecord> LlmProviderSelections => Set<LlmProviderSelectionRecord>();

    public DbSet<BudgetPolicyRecord> BudgetPolicies => Set<BudgetPolicyRecord>();

    public DbSet<BudgetUsageRecord> BudgetUsages => Set<BudgetUsageRecord>();

    public DbSet<BudgetReservationRecord> BudgetReservations => Set<BudgetReservationRecord>();

    public DbSet<GraphAssetRecord> GraphAssets => Set<GraphAssetRecord>();

    public DbSet<GraphAssetEdgeRecord> GraphAssetEdges => Set<GraphAssetEdgeRecord>();

    public DbSet<GraphExplorationNodeRecord> GraphExplorationNodes => Set<GraphExplorationNodeRecord>();

    public DbSet<GraphExplorationEdgeRecord> GraphExplorationEdges => Set<GraphExplorationEdgeRecord>();

    public DbSet<GraphAnchorRecord> GraphAnchors => Set<GraphAnchorRecord>();

    public DbSet<McpServerRecord> McpServers => Set<McpServerRecord>();

    public DbSet<ToolDefinitionRecord> ToolDefinitions => Set<ToolDefinitionRecord>();

    public DbSet<ToolAllowlistRecord> ToolAllowlists => Set<ToolAllowlistRecord>();

    public DbSet<PlanRecord> Plans => Set<PlanRecord>();

    public DbSet<IntentRecord> Intents => Set<IntentRecord>();

    public DbSet<ExecutionTraceRecord> ExecutionTraces => Set<ExecutionTraceRecord>();

    public DbSet<RateLimitCounterRecord> RateLimitCounters => Set<RateLimitCounterRecord>();

    public DbSet<EvidenceRecordRecord> EvidenceRecords => Set<EvidenceRecordRecord>();

    public DbSet<EvidenceBlobRecord> EvidenceBlobs => Set<EvidenceBlobRecord>();

    public DbSet<FindingRecord> Findings => Set<FindingRecord>();

    public DbSet<RecordedHttpFlowRecord> RecordedHttpFlows => Set<RecordedHttpFlowRecord>();

    public DbSet<EngagementCredentialRecord> EngagementCredentials => Set<EngagementCredentialRecord>();

    public DbSet<InterceptionRuleRecord> InterceptionRules => Set<InterceptionRuleRecord>();

    public DbSet<AssetInterceptionRuleRecord> AssetInterceptionRules => Set<AssetInterceptionRuleRecord>();

    public DbSet<AccountRecord> Accounts => Set<AccountRecord>();

    public DbSet<PasswordResetTokenRecord> PasswordResetTokens => Set<PasswordResetTokenRecord>();

    public DbSet<ChatConversationRecord> ChatConversations => Set<ChatConversationRecord>();

    public DbSet<ChatMessageRecord> ChatMessages => Set<ChatMessageRecord>();

    public DbSet<AgentDefinitionRecord> AgentDefinitions => Set<AgentDefinitionRecord>();

    public DbSet<SkillDefinitionRecord> SkillDefinitions => Set<SkillDefinitionRecord>();

    public DbSet<LlmProfileRecord> LlmProfiles => Set<LlmProfileRecord>();

    public DbSet<EngagementLlmProfileRecord> EngagementLlmProfiles => Set<EngagementLlmProfileRecord>();

    public DbSet<FindingEvidenceRecord> FindingEvidence => Set<FindingEvidenceRecord>();

    public DbSet<FindingTransitionRecord> FindingTransitions => Set<FindingTransitionRecord>();

    public DbSet<FindingRetestRecord> FindingRetests => Set<FindingRetestRecord>();

    public DbSet<BrowserCaptureSessionRecord> BrowserCaptureSessions =>
        Set<BrowserCaptureSessionRecord>();

    public DbSet<AuthSessionRecord> AuthSessions => Set<AuthSessionRecord>();

    public DbSet<AgentCredentialRecord> AgentCredentials => Set<AgentCredentialRecord>();

    public DbSet<SecretRecord> Secrets => Set<SecretRecord>();

    public DbSet<RetentionPolicyRecord> RetentionPolicies => Set<RetentionPolicyRecord>();

    public DbSet<LegalHoldRecord> LegalHolds => Set<LegalHoldRecord>();

    public DbSet<EngagementArchiveRecord> EngagementArchives => Set<EngagementArchiveRecord>();

    public DbSet<TicketConnectionRecord> TicketConnections => Set<TicketConnectionRecord>();

    public DbSet<TicketLinkRecord> TicketLinks => Set<TicketLinkRecord>();

    public DbSet<SiemConfigurationRecord> SiemConfigurations => Set<SiemConfigurationRecord>();

    public DbSet<WebhookSubscriptionRecord> WebhookSubscriptions =>
        Set<WebhookSubscriptionRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        ConfigureLlmProviderSelections(modelBuilder);
        ConfigureBudgets(modelBuilder);
        ConfigureGraph(modelBuilder);
        ConfigureTools(modelBuilder);
        ConfigurePlanner(modelBuilder);
        ConfigureTraces(modelBuilder);
        ConfigureRateLimits(modelBuilder);
        ConfigureEvidence(modelBuilder);
        ConfigureFindings(modelBuilder);
        ConfigureAuthSessions(modelBuilder);
        ConfigureAgentCredentials(modelBuilder);
        ConfigureSecrets(modelBuilder);
        ConfigureRetention(modelBuilder);
        ConfigureArchives(modelBuilder);
        ConfigureIntegrations(modelBuilder);
        ConfigureSiem(modelBuilder);
        ConfigureWebhooks(modelBuilder);
        ApplyTenantFilters(modelBuilder);

        ConfigureAuditEntries(modelBuilder);
        ConfigureEngagements(modelBuilder);
        ConfigureEngagementWorkspace(modelBuilder);
        ConfigureRecordedHttpFlows(modelBuilder);
        ConfigureEngagementCredentials(modelBuilder);
        ConfigureInterceptionRules(modelBuilder);
        ConfigureAccounts(modelBuilder);
        ConfigurePasswordResetTokens(modelBuilder);
        ConfigureChat(modelBuilder);
        ConfigureSystemRegistry(modelBuilder);
        ConfigureLlmAdmin(modelBuilder);
        ConfigureRulesOfEngagement(modelBuilder);
        ConfigureActionPolicies(modelBuilder);
        ConfigureApprovalRequests(modelBuilder);
        ConfigureStopStates(modelBuilder);
        ConfigureEngagementTemplates(modelBuilder);

        var setting = modelBuilder.Entity<SystemSetting>();
        setting.ToTable("system_settings");
        setting.HasKey(item => new { item.TenantId, item.Key });
        setting.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        setting.Property(item => item.Key)
            .HasColumnName("key")
            .HasMaxLength(200);
        setting.Property(item => item.Value)
            .HasColumnName("value")
            .HasMaxLength(4000);
        setting.Property(item => item.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");
        setting.HasIndex(item => item.Key)
            .HasDatabaseName("ix_system_settings_key");
    }

    private static void ConfigureEngagements(ModelBuilder modelBuilder)
    {
        var engagement = modelBuilder.Entity<EngagementRecord>();
        engagement.ToTable("engagements");
        engagement.HasKey(item => new { item.TenantId, item.Id });
        engagement.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        engagement.Property(item => item.Id)
            .HasColumnName("id");
        engagement.Property(item => item.Name)
            .HasColumnName("name")
            .HasMaxLength(200);
        engagement.Property(item => item.State)
            .HasColumnName("state")
            .HasConversion<string>()
            .HasMaxLength(30);
        engagement.Property(item => item.CreatedAtUtc)
            .HasColumnName("created_at_utc");
        engagement.Property(item => item.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");
        engagement.Property(item => item.CreatedBy)
            .HasColumnName("created_by")
            .HasMaxLength(200);
        engagement.Property(item => item.Version)
            .HasColumnName("version")
            .IsConcurrencyToken();
        engagement.Property(item => item.TemplateId)
            .HasColumnName("template_id");
        engagement.Property(item => item.TemplateVersion)
            .HasColumnName("template_version");
        engagement.HasIndex(item => new { item.TenantId, item.State })
            .HasDatabaseName("ix_engagements_tenant_state");
    }

    private static void ConfigureEngagementWorkspace(ModelBuilder modelBuilder)
    {
        var metadata = modelBuilder.Entity<EngagementMetadataRecord>();
        metadata.ToTable("engagement_metadata");
        metadata.HasKey(item => new { item.TenantId, item.EngagementId });
        metadata.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        metadata.Property(item => item.EngagementId).HasColumnName("engagement_id");
        metadata.Property(item => item.Description).HasColumnName("description").HasMaxLength(500);
        metadata.Property(item => item.Goal).HasColumnName("goal").HasMaxLength(1000);
        metadata.Property(item => item.CategoryId).HasColumnName("category_id");
        metadata.Property(item => item.TargetUrl).HasColumnName("target_url").HasMaxLength(2048);
        metadata.Property(item => item.IsStarred).HasColumnName("is_starred");
        metadata.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");

        var category = modelBuilder.Entity<EngagementCategoryRecord>();
        category.ToTable("engagement_categories");
        category.HasKey(item => new { item.TenantId, item.Id });
        category.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        category.Property(item => item.Id).HasColumnName("id");
        category.Property(item => item.Name).HasColumnName("name").HasMaxLength(80);
        category.Property(item => item.ColorHex).HasColumnName("color_hex").HasMaxLength(7);
        category.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        category.HasIndex(item => new { item.TenantId, item.Name })
            .HasDatabaseName("ix_engagement_categories_tenant_name")
            .IsUnique();
    }

    private static void ConfigureRecordedHttpFlows(ModelBuilder modelBuilder)
    {
        var flow = modelBuilder.Entity<RecordedHttpFlowRecord>();
        flow.ToTable("recorded_http_flows");
        flow.HasKey(item => new { item.TenantId, item.Id });
        flow.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        flow.Property(item => item.Id).HasColumnName("id");
        flow.Property(item => item.EngagementId).HasColumnName("engagement_id");
        flow.Property(item => item.Source).HasColumnName("source").HasMaxLength(40);
        flow.Property(item => item.TimestampUtc).HasColumnName("timestamp_utc");
        flow.Property(item => item.Host).HasColumnName("host").HasMaxLength(255);
        flow.Property(item => item.Method).HasColumnName("method").HasMaxLength(16);
        flow.Property(item => item.Url).HasColumnName("url").HasMaxLength(2000);
        flow.Property(item => item.Path).HasColumnName("path").HasMaxLength(1000);
        flow.Property(item => item.StatusCode).HasColumnName("status_code");
        flow.Property(item => item.ContentType).HasColumnName("content_type").HasMaxLength(200);
        flow.Property(item => item.ResponseSizeBytes).HasColumnName("response_size_bytes");
        flow.Property(item => item.RedactedRequestHeaders).HasColumnName("redacted_request_headers").HasMaxLength(8000);
        flow.Property(item => item.RedactedRequestBodyPreview).HasColumnName("redacted_request_body_preview").HasMaxLength(4096);
        flow.Property(item => item.RedactedResponseHeaders).HasColumnName("redacted_response_headers").HasMaxLength(8000);
        flow.Property(item => item.RedactedResponseBodyPreview).HasColumnName("redacted_response_body_preview").HasMaxLength(4096);
        flow.Property(item => item.EvidenceId).HasColumnName("evidence_id");
        flow.Property(item => item.Sha256Hash).HasColumnName("sha256_hash").HasMaxLength(64);
        flow.HasIndex(item => new { item.TenantId, item.EngagementId, item.TimestampUtc })
            .HasDatabaseName("ix_http_flows_tenant_engagement_time");
        flow.HasIndex(item => new { item.TenantId, item.Host })
            .HasDatabaseName("ix_http_flows_tenant_host");
    }

    private static void ConfigureEngagementCredentials(ModelBuilder modelBuilder)
    {
        var credential = modelBuilder.Entity<EngagementCredentialRecord>();
        credential.ToTable("engagement_credentials");
        credential.HasKey(item => new { item.TenantId, item.Id });
        credential.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        credential.Property(item => item.Id).HasColumnName("id");
        credential.Property(item => item.EngagementId).HasColumnName("engagement_id");
        credential.Property(item => item.Principal).HasColumnName("principal").HasMaxLength(300);
        credential.Property(item => item.TargetService).HasColumnName("target_service").HasMaxLength(300);
        credential.Property(item => item.CredentialKind).HasColumnName("credential_kind").HasMaxLength(60);
        credential.Property(item => item.SourceReference).HasColumnName("source_reference").HasMaxLength(500);
        credential.Property(item => item.ProtectedSecret).HasColumnName("protected_secret").HasMaxLength(8000);
        credential.Property(item => item.MaskedPreview).HasColumnName("masked_preview").HasMaxLength(32);
        credential.Property(item => item.DiscoveredAtUtc).HasColumnName("discovered_at_utc");
        credential.HasIndex(item => new { item.TenantId, item.EngagementId })
            .HasDatabaseName("ix_engagement_credentials_tenant_engagement");
    }

    private static void ConfigureInterceptionRules(ModelBuilder modelBuilder)
    {
        var rule = modelBuilder.Entity<InterceptionRuleRecord>();
        rule.ToTable("interception_rules");
        rule.HasKey(item => new { item.TenantId, item.Id });
        rule.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        rule.Property(item => item.Id).HasColumnName("id");
        rule.Property(item => item.EngagementId).HasColumnName("engagement_id");
        rule.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
        rule.Property(item => item.MatcherKind).HasColumnName("matcher_kind").HasMaxLength(30);
        rule.Property(item => item.Pattern).HasColumnName("pattern").HasMaxLength(2000);
        rule.Property(item => item.Action).HasColumnName("action").HasMaxLength(20);
        rule.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(1000);
        rule.Property(item => item.Priority).HasColumnName("priority");
        rule.Property(item => item.Enabled).HasColumnName("enabled");

        var assetRule = modelBuilder.Entity<AssetInterceptionRuleRecord>();
        assetRule.ToTable("asset_interception_rules");
        assetRule.HasKey(item => new { item.TenantId, item.Id });
        assetRule.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        assetRule.Property(item => item.Id).HasColumnName("id");
        assetRule.Property(item => item.Pattern).HasColumnName("pattern").HasMaxLength(500);
        assetRule.Property(item => item.PatternKind).HasColumnName("pattern_kind").HasMaxLength(30);
        assetRule.Property(item => item.GateMode).HasColumnName("gate_mode").HasMaxLength(30);
        assetRule.Property(item => item.Notes).HasColumnName("notes").HasMaxLength(1000);
        assetRule.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
    }

    private static void ConfigureChat(ModelBuilder modelBuilder)
    {
        var conversation = modelBuilder.Entity<ChatConversationRecord>();
        conversation.ToTable("chat_conversations");
        conversation.HasKey(item => new { item.TenantId, item.Id });
        conversation.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        conversation.Property(item => item.Id).HasColumnName("id");
        conversation.Property(item => item.EngagementId).HasColumnName("engagement_id");
        conversation.Property(item => item.AgentId).HasColumnName("agent_id").HasMaxLength(80);
        conversation.Property(item => item.Title).HasColumnName("title").HasMaxLength(200);
        conversation.Property(item => item.CreatedBy).HasColumnName("created_by").HasMaxLength(200);
        conversation.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        conversation.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");

        var message = modelBuilder.Entity<ChatMessageRecord>();
        message.ToTable("chat_messages");
        message.HasKey(item => new { item.TenantId, item.Id });
        message.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        message.Property(item => item.Id).HasColumnName("id");
        message.Property(item => item.ConversationId).HasColumnName("conversation_id");
        message.Property(item => item.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(20);
        message.Property(item => item.Content).HasColumnName("content").HasMaxLength(8000);
        message.Property(item => item.ReferencesJson).HasColumnName("references_json").HasMaxLength(8000);
        message.Property(item => item.ToolTracesJson).HasColumnName("tool_traces_json").HasMaxLength(8000);
        message.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        message.HasIndex(item => new { item.TenantId, item.ConversationId, item.CreatedAtUtc })
            .HasDatabaseName("ix_chat_messages_tenant_conversation_time");
    }

    private static void ConfigurePasswordResetTokens(ModelBuilder modelBuilder)
    {
        var token = modelBuilder.Entity<PasswordResetTokenRecord>();
        token.ToTable("account_reset_tokens");
        token.HasKey(item => new { item.TenantId, item.Id });
        token.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        token.Property(item => item.Id).HasColumnName("id");
        token.Property(item => item.AccountId).HasColumnName("account_id");
        token.Property(item => item.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
        token.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        token.Property(item => item.ExpiresAtUtc).HasColumnName("expires_at_utc");
        token.Property(item => item.UsedAtUtc).HasColumnName("used_at_utc");
        token.HasIndex(item => item.TokenHash)
            .HasDatabaseName("ix_account_reset_tokens_hash")
            .IsUnique();
        token.HasIndex(item => new { item.TenantId, item.AccountId })
            .HasDatabaseName("ix_account_reset_tokens_tenant_account");
    }

    private static void ConfigureAccounts(ModelBuilder modelBuilder)
    {
        var account = modelBuilder.Entity<AccountRecord>();
        account.ToTable("accounts");
        account.HasKey(item => new { item.TenantId, item.Id });
        account.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        account.Property(item => item.Id).HasColumnName("id");
        account.Property(item => item.Email).HasColumnName("email").HasMaxLength(320);
        account.Property(item => item.NormalizedEmail).HasColumnName("normalized_email").HasMaxLength(320);
        account.Property(item => item.DisplayName).HasColumnName("display_name").HasMaxLength(200);
        account.Property(item => item.RolesJson).HasColumnName("roles_json").HasMaxLength(512);
        account.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        account.Property(item => item.PasswordHash).HasColumnName("password_hash").HasMaxLength(512);
        account.Property(item => item.FailedLoginCount).HasColumnName("failed_login_count");
        account.Property(item => item.LockoutEndUtc).HasColumnName("lockout_end_utc");
        account.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        account.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
        account.Property(item => item.Revision).HasColumnName("revision").IsConcurrencyToken();
        account.HasIndex(item => item.NormalizedEmail)
            .HasDatabaseName("ix_accounts_normalized_email")
            .IsUnique();
        account.HasIndex(item => new { item.TenantId, item.Status })
            .HasDatabaseName("ix_accounts_tenant_status");
    }

    private static void ConfigureSystemRegistry(ModelBuilder modelBuilder)
    {
        var agent = modelBuilder.Entity<AgentDefinitionRecord>();
        agent.ToTable("agent_definitions");
        agent.HasKey(item => new { item.TenantId, item.Id });
        agent.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        agent.Property(item => item.Id).HasColumnName("id");
        agent.Property(item => item.Key).HasColumnName("key").HasMaxLength(80);
        agent.Property(item => item.DisplayName).HasColumnName("display_name").HasMaxLength(200);
        agent.Property(item => item.Description).HasColumnName("description").HasMaxLength(1000);
        agent.Property(item => item.IsBuiltIn).HasColumnName("is_built_in");
        agent.Property(item => item.SystemPrompt).HasColumnName("system_prompt").HasMaxLength(8000);
        agent.Property(item => item.ModelProfileId).HasColumnName("model_profile_id").HasMaxLength(200);
        agent.Property(item => item.BoundMcpIdsJson).HasColumnName("bound_mcp_ids").HasMaxLength(2000);
        agent.Property(item => item.BoundSkillIdsJson).HasColumnName("bound_skill_ids").HasMaxLength(2000);
        agent.Property(item => item.BoundToolIdsJson).HasColumnName("bound_tool_ids").HasMaxLength(2000);
        agent.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        agent.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
        agent.HasIndex(item => new { item.TenantId, item.Key }).IsUnique();

        var skill = modelBuilder.Entity<SkillDefinitionRecord>();
        skill.ToTable("skill_definitions");
        skill.HasKey(item => new { item.TenantId, item.Id });
        skill.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        skill.Property(item => item.Id).HasColumnName("id");
        skill.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
        skill.Property(item => item.Description).HasColumnName("description").HasMaxLength(1000);
        skill.Property(item => item.ContentMarkdown).HasColumnName("content_markdown").HasMaxLength(20000);
        skill.Property(item => item.Enabled).HasColumnName("enabled");
        skill.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
    }

    private static void ConfigureLlmAdmin(ModelBuilder modelBuilder)
    {
        var profile = modelBuilder.Entity<LlmProfileRecord>();
        profile.ToTable("llm_profiles");
        profile.HasKey(item => new { item.TenantId, item.Id });
        profile.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        profile.Property(item => item.Id).HasColumnName("id");
        profile.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
        profile.Property(item => item.ProviderKind).HasColumnName("provider_kind").HasMaxLength(80);
        profile.Property(item => item.ModelId).HasColumnName("model_id").HasMaxLength(200);
        profile.Property(item => item.BaseUrl).HasColumnName("base_url").HasMaxLength(500);
        profile.Property(item => item.ProtectedApiKey).HasColumnName("protected_api_key").HasMaxLength(4000);
        profile.Property(item => item.KeySuffix).HasColumnName("key_suffix").HasMaxLength(8);
        profile.Property(item => item.RequestsPerMinute).HasColumnName("requests_per_minute");
        profile.Property(item => item.RequestsPerSecond).HasColumnName("requests_per_second");
        profile.Property(item => item.Priority).HasColumnName("priority");
        profile.Property(item => item.ThinkingMode).HasColumnName("thinking_mode").HasMaxLength(40);
        profile.Property(item => item.IsActiveDefault).HasColumnName("is_active_default");
        profile.Property(item => item.CircuitTrippedUntilUtc).HasColumnName("circuit_tripped_until_utc");
        profile.Property(item => item.FailureCount).HasColumnName("failure_count");
        profile.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        profile.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");

        var engagement = modelBuilder.Entity<EngagementLlmProfileRecord>();
        engagement.ToTable("engagement_llm_profiles");
        engagement.HasKey(item => new { item.TenantId, item.EngagementId });
        engagement.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        engagement.Property(item => item.EngagementId).HasColumnName("engagement_id");
        engagement.Property(item => item.ProfileIdsJson).HasColumnName("profile_ids").HasMaxLength(2000);
        engagement.Property(item => item.RotateWorkers).HasColumnName("rotate_workers");
    }

    private static void ConfigureRulesOfEngagement(ModelBuilder modelBuilder)
    {
        var roe = modelBuilder.Entity<RulesOfEngagementRecord>();
        roe.ToTable("rules_of_engagement");
        roe.HasKey(item => new { item.TenantId, item.EngagementId, item.Version });
        roe.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        roe.Property(item => item.Id)
            .HasColumnName("id");
        roe.Property(item => item.EngagementId)
            .HasColumnName("engagement_id");
        roe.Property(item => item.Version)
            .HasColumnName("version");
        roe.Property(item => item.AmendsVersion)
            .HasColumnName("amends_version");
        roe.Property(item => item.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(20);
        roe.Property(item => item.AuthorizingParty)
            .HasColumnName("authorizing_party")
            .HasMaxLength(300);
        roe.Property(item => item.DocumentHash)
            .HasColumnName("document_hash")
            .HasMaxLength(64);
        roe.Property(item => item.SignatureMetadata)
            .HasColumnName("signature_metadata")
            .HasMaxLength(2000);
        roe.Property(item => item.ValidFromUtc)
            .HasColumnName("valid_from_utc");
        roe.Property(item => item.ValidUntilUtc)
            .HasColumnName("valid_until_utc");
        roe.Property(item => item.TimeZoneId)
            .HasColumnName("time_zone_id")
            .HasMaxLength(100);
        roe.Property(item => item.AllowRulesJson)
            .HasColumnName("allow_rules_json")
            .HasColumnType("text");
        roe.Property(item => item.DenyRulesJson)
            .HasColumnName("deny_rules_json")
            .HasColumnType("text");
        roe.Property(item => item.PermittedActionClassesJson)
            .HasColumnName("permitted_action_classes_json")
            .HasColumnType("text");
        roe.Property(item => item.RateLimitsJson)
            .HasColumnName("rate_limits_json")
            .HasColumnType("text");
        roe.Property(item => item.CreatedBy)
            .HasColumnName("created_by")
            .HasMaxLength(200);
        roe.Property(item => item.CreatedAtUtc)
            .HasColumnName("created_at_utc");
        roe.Property(item => item.ApprovedBy)
            .HasColumnName("approved_by")
            .HasMaxLength(200);
        roe.Property(item => item.ApprovedAtUtc)
            .HasColumnName("approved_at_utc");
        roe.Property(item => item.ApprovalCorrelationId)
            .HasColumnName("approval_correlation_id")
            .HasMaxLength(200);
        roe.Property(item => item.Revision)
            .HasColumnName("revision")
            .IsConcurrencyToken();
        roe.HasIndex(item => new { item.TenantId, item.Id })
            .IsUnique()
            .HasDatabaseName("ux_rules_of_engagement_tenant_id");
        roe.HasIndex(item => new { item.TenantId, item.EngagementId, item.Status })
            .HasDatabaseName("ix_rules_of_engagement_tenant_status");
    }

    private static void ConfigureActionPolicies(ModelBuilder modelBuilder)
    {
        var policy = modelBuilder.Entity<ActionPolicyRecord>();
        policy.ToTable("action_policies");
        policy.HasKey(item => new { item.TenantId, item.EngagementId });
        policy.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        policy.Property(item => item.EngagementId)
            .HasColumnName("engagement_id");
        policy.Property(item => item.Version)
            .HasColumnName("version");
        policy.Property(item => item.Revision)
            .HasColumnName("revision")
            .IsConcurrencyToken();
        policy.Property(item => item.ModesJson)
            .HasColumnName("modes_json")
            .HasColumnType("text");
        policy.Property(item => item.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");
        policy.Property(item => item.UpdatedBy)
            .HasColumnName("updated_by")
            .HasMaxLength(200);
    }

    private static void ConfigureApprovalRequests(ModelBuilder modelBuilder)
    {
        var approval = modelBuilder.Entity<ApprovalRequestRecord>();
        approval.ToTable("approval_requests");
        approval.HasKey(item => new { item.TenantId, item.Id });
        approval.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        approval.Property(item => item.Id)
            .HasColumnName("id");
        approval.Property(item => item.EngagementId)
            .HasColumnName("engagement_id");
        approval.Property(item => item.ActionName)
            .HasColumnName("action_name")
            .HasMaxLength(200);
        approval.Property(item => item.ActionClass)
            .HasColumnName("action_class")
            .HasConversion<string>()
            .HasMaxLength(30);
        approval.Property(item => item.TargetHost)
            .HasColumnName("target_host")
            .HasMaxLength(253);
        approval.Property(item => item.TargetPort)
            .HasColumnName("target_port");
        approval.Property(item => item.RequestedBy)
            .HasColumnName("requested_by")
            .HasMaxLength(200);
        approval.Property(item => item.RequestReason)
            .HasColumnName("request_reason")
            .HasMaxLength(1000);
        approval.Property(item => item.RequestedAtUtc)
            .HasColumnName("requested_at_utc");
        approval.Property(item => item.ExpiresAtUtc)
            .HasColumnName("expires_at_utc");
        approval.Property(item => item.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(20);
        approval.Property(item => item.DecidedBy)
            .HasColumnName("decided_by")
            .HasMaxLength(200);
        approval.Property(item => item.DecidedAtUtc)
            .HasColumnName("decided_at_utc");
        approval.Property(item => item.DecisionReason)
            .HasColumnName("decision_reason")
            .HasMaxLength(1000);
        approval.Property(item => item.ConsumedAtUtc)
            .HasColumnName("consumed_at_utc");
        approval.Property(item => item.Revision)
            .HasColumnName("revision")
            .IsConcurrencyToken();
        approval.HasIndex(item => new { item.TenantId, item.EngagementId, item.Status })
            .HasDatabaseName("ix_approval_requests_tenant_status");
    }

    private static void ConfigureStopStates(ModelBuilder modelBuilder)
    {
        var stop = modelBuilder.Entity<StopStateRecord>();
        stop.ToTable("stop_states");
        stop.HasKey(item => new { item.TenantId, item.Scope, item.EngagementId });
        stop.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        stop.Property(item => item.Scope)
            .HasColumnName("scope")
            .HasConversion<string>()
            .HasMaxLength(20);
        stop.Property(item => item.EngagementId)
            .HasColumnName("engagement_id");
        stop.Property(item => item.IsStopped)
            .HasColumnName("is_stopped");
        stop.Property(item => item.Reason)
            .HasColumnName("reason")
            .HasMaxLength(1000);
        stop.Property(item => item.StoppedBy)
            .HasColumnName("stopped_by")
            .HasMaxLength(200);
        stop.Property(item => item.StoppedByCategory)
            .HasColumnName("stopped_by_category")
            .HasConversion<string>()
            .HasMaxLength(20);
        stop.Property(item => item.StoppedAtUtc)
            .HasColumnName("stopped_at_utc");
        stop.Property(item => item.ClearedBy)
            .HasColumnName("cleared_by")
            .HasMaxLength(200);
        stop.Property(item => item.ClearedAtUtc)
            .HasColumnName("cleared_at_utc");
        stop.Property(item => item.Revision)
            .HasColumnName("revision")
            .IsConcurrencyToken();
    }

    private static void ConfigureEngagementTemplates(ModelBuilder modelBuilder)
    {
        var template = modelBuilder.Entity<EngagementTemplateRecord>();
        template.ToTable("engagement_templates");
        template.HasKey(item => new { item.TenantId, item.Id });
        template.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        template.Property(item => item.Id)
            .HasColumnName("id");
        template.Property(item => item.Name)
            .HasColumnName("name")
            .HasMaxLength(200);
        template.Property(item => item.Version)
            .HasColumnName("version");
        template.Property(item => item.Revision)
            .HasColumnName("revision")
            .IsConcurrencyToken();
        template.Property(item => item.ModesJson)
            .HasColumnName("modes_json")
            .HasColumnType("text");
        template.Property(item => item.BudgetMaxActions)
            .HasColumnName("budget_max_actions");
        template.Property(item => item.BudgetMaxTokens)
            .HasColumnName("budget_max_tokens");
        template.Property(item => item.BudgetMaxDurationSeconds)
            .HasColumnName("budget_max_duration_seconds");
        template.Property(item => item.RateLimitsJson)
            .HasColumnName("rate_limits_json")
            .HasColumnType("text");
        template.Property(item => item.ToolProfilesJson)
            .HasColumnName("tool_profiles_json")
            .HasColumnType("text");
        template.Property(item => item.CreatedBy)
            .HasColumnName("created_by")
            .HasMaxLength(200);
        template.Property(item => item.CreatedAtUtc)
            .HasColumnName("created_at_utc");
        template.Property(item => item.UpdatedBy)
            .HasColumnName("updated_by")
            .HasMaxLength(200);
        template.Property(item => item.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");
        template.HasIndex(item => new { item.TenantId, item.Name })
            .HasDatabaseName("ix_engagement_templates_tenant_name");
    }

    private static void ConfigureLlmProviderSelections(ModelBuilder modelBuilder)
    {
        var selection = modelBuilder.Entity<LlmProviderSelectionRecord>();
        selection.ToTable("llm_provider_selections");
        selection.HasKey(item => new { item.TenantId, item.EngagementId, item.IntentId });
        selection.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        selection.Property(item => item.EngagementId)
            .HasColumnName("engagement_id");
        selection.Property(item => item.IntentId)
            .HasColumnName("intent_id")
            .HasMaxLength(200);
        selection.Property(item => item.Provider)
            .HasColumnName("provider")
            .HasMaxLength(100);
        selection.Property(item => item.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");
    }

    private static void ConfigureBudgets(ModelBuilder modelBuilder)
    {
        var policy = modelBuilder.Entity<BudgetPolicyRecord>();
        policy.ToTable("llm_budget_policies");
        policy.HasKey(item => new { item.TenantId, item.EngagementId });
        policy.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        policy.Property(item => item.EngagementId).HasColumnName("engagement_id");
        policy.Property(item => item.EngagementTokenCap).HasColumnName("engagement_token_cap");
        policy.Property(item => item.EngagementTurnCap).HasColumnName("engagement_turn_cap");
        policy.Property(item => item.WorkerTokenCap).HasColumnName("worker_token_cap");
        policy.Property(item => item.WorkerTurnCap).HasColumnName("worker_turn_cap");
        policy.Property(item => item.WrapUpThresholdPercent).HasColumnName("wrap_up_threshold_percent");
        policy.Property(item => item.Revision).HasColumnName("revision").IsConcurrencyToken();
        policy.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
        policy.Property(item => item.UpdatedBy).HasColumnName("updated_by").HasMaxLength(200);

        var usage = modelBuilder.Entity<BudgetUsageRecord>();
        usage.ToTable("llm_budget_usage");
        usage.HasKey(item => new { item.TenantId, item.EngagementId, item.Scope, item.WorkerId });
        usage.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        usage.Property(item => item.EngagementId).HasColumnName("engagement_id");
        usage.Property(item => item.Scope).HasColumnName("scope").HasConversion<string>().HasMaxLength(20);
        usage.Property(item => item.WorkerId).HasColumnName("worker_id").HasMaxLength(200);
        usage.Property(item => item.TokenCap).HasColumnName("token_cap");
        usage.Property(item => item.TurnCap).HasColumnName("turn_cap");
        usage.Property(item => item.TokensUsed).HasColumnName("tokens_used");
        usage.Property(item => item.TurnsUsed).HasColumnName("turns_used");

        var reservation = modelBuilder.Entity<BudgetReservationRecord>();
        reservation.ToTable("llm_budget_reservations");
        reservation.HasKey(item => new { item.TenantId, item.Id });
        reservation.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        reservation.Property(item => item.Id).HasColumnName("id");
        reservation.Property(item => item.EngagementId).HasColumnName("engagement_id");
        reservation.Property(item => item.WorkerId).HasColumnName("worker_id").HasMaxLength(200);
        reservation.Property(item => item.IntentId).HasColumnName("intent_id").HasMaxLength(200);
        reservation.Property(item => item.EstimatedTokens).HasColumnName("estimated_tokens");
        reservation.Property(item => item.ActualTokens).HasColumnName("actual_tokens");
        reservation.Property(item => item.IsEstimated).HasColumnName("is_estimated");
        reservation.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        reservation.Property(item => item.ReservedAtUtc).HasColumnName("reserved_at_utc");
        reservation.Property(item => item.ReconciledAtUtc).HasColumnName("reconciled_at_utc");
        reservation.HasIndex(item => new { item.TenantId, item.EngagementId })
            .HasDatabaseName("ix_llm_budget_reservations_engagement");
    }

    private static void ConfigureGraph(ModelBuilder modelBuilder)
    {
        var asset = modelBuilder.Entity<GraphAssetRecord>();
        asset.ToTable("graph_assets");
        asset.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        asset.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        asset.Property(item => item.EngagementId).HasColumnName("engagement_id");
        asset.Property(item => item.Id).HasColumnName("id");
        asset.Property(item => item.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20);
        asset.Property(item => item.Value).HasColumnName("value").HasMaxLength(500);
        asset.Property(item => item.Source).HasColumnName("source").HasMaxLength(200);
        asset.Property(item => item.Provenance).HasColumnName("provenance").HasMaxLength(1000);
        asset.Property(item => item.DiscoveredAtUtc).HasColumnName("discovered_at_utc");
        asset.HasIndex(item => new { item.TenantId, item.EngagementId })
            .HasDatabaseName("ix_graph_assets_engagement");

        var assetEdge = modelBuilder.Entity<GraphAssetEdgeRecord>();
        assetEdge.ToTable("graph_asset_edges");
        assetEdge.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        assetEdge.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        assetEdge.Property(item => item.EngagementId).HasColumnName("engagement_id");
        assetEdge.Property(item => item.Id).HasColumnName("id");
        assetEdge.Property(item => item.FromAssetId).HasColumnName("from_asset_id");
        assetEdge.Property(item => item.ToAssetId).HasColumnName("to_asset_id");
        assetEdge.Property(item => item.Relationship).HasColumnName("relationship").HasConversion<string>().HasMaxLength(20);
        assetEdge.Property(item => item.Provenance).HasColumnName("provenance").HasMaxLength(1000);

        var node = modelBuilder.Entity<GraphExplorationNodeRecord>();
        node.ToTable("graph_exploration_nodes");
        node.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        node.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        node.Property(item => item.EngagementId).HasColumnName("engagement_id");
        node.Property(item => item.Id).HasColumnName("id");
        node.Property(item => item.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20);
        node.Property(item => item.Key).HasColumnName("key").HasMaxLength(200);
        node.Property(item => item.Label).HasColumnName("label").HasMaxLength(500);
        node.Property(item => item.Coverage).HasColumnName("coverage").HasConversion<string>().HasMaxLength(20);
        node.Property(item => item.Provenance).HasColumnName("provenance").HasMaxLength(1000);
        node.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        node.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
        node.HasIndex(item => new { item.TenantId, item.EngagementId, item.Type })
            .HasDatabaseName("ix_graph_nodes_engagement_type");

        var nodeEdge = modelBuilder.Entity<GraphExplorationEdgeRecord>();
        nodeEdge.ToTable("graph_exploration_edges");
        nodeEdge.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        nodeEdge.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        nodeEdge.Property(item => item.EngagementId).HasColumnName("engagement_id");
        nodeEdge.Property(item => item.Id).HasColumnName("id");
        nodeEdge.Property(item => item.FromNodeId).HasColumnName("from_node_id");
        nodeEdge.Property(item => item.ToNodeId).HasColumnName("to_node_id");
        nodeEdge.Property(item => item.EdgeType).HasColumnName("edge_type").HasConversion<string>().HasMaxLength(20);
        nodeEdge.Property(item => item.Provenance).HasColumnName("provenance").HasMaxLength(1000);

        var anchor = modelBuilder.Entity<GraphAnchorRecord>();
        anchor.ToTable("graph_anchors");
        anchor.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        anchor.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        anchor.Property(item => item.EngagementId).HasColumnName("engagement_id");
        anchor.Property(item => item.Id).HasColumnName("id");
        anchor.Property(item => item.NodeId).HasColumnName("node_id");
        anchor.Property(item => item.AssetId).HasColumnName("asset_id");
        anchor.Property(item => item.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(500);
        anchor.Property(item => item.Provenance).HasColumnName("provenance").HasMaxLength(1000);
        anchor.HasIndex(item => new { item.TenantId, item.EngagementId, item.AssetId })
            .HasDatabaseName("ix_graph_anchors_asset");
    }

    private static void ConfigureTools(ModelBuilder modelBuilder)
    {
        var server = modelBuilder.Entity<McpServerRecord>();
        server.ToTable("mcp_servers");
        server.HasKey(item => new { item.TenantId, item.Id });
        server.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        server.Property(item => item.Id).HasColumnName("id");
        server.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
        server.Property(item => item.Endpoint).HasColumnName("endpoint").HasMaxLength(500);
        server.Property(item => item.Version).HasColumnName("version");
        server.Property(item => item.IsEnabled).HasColumnName("is_enabled");
        server.Property(item => item.Revision).HasColumnName("revision");
        server.Property(item => item.ApprovedBy).HasColumnName("approved_by").HasMaxLength(200);
        server.Property(item => item.ApprovedAtUtc).HasColumnName("approved_at_utc");
        server.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        server.HasIndex(item => new { item.TenantId, item.Name, item.Version })
            .IsUnique()
            .HasDatabaseName("ux_mcp_servers_tenant_name_version");

        var tool = modelBuilder.Entity<ToolDefinitionRecord>();
        tool.ToTable("tool_definitions");
        tool.HasKey(item => new { item.TenantId, item.Id });
        tool.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        tool.Property(item => item.Id).HasColumnName("id");
        tool.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
        tool.Property(item => item.Version).HasColumnName("version");
        tool.Property(item => item.Description).HasColumnName("description").HasMaxLength(1000);
        tool.Property(item => item.ActionClass).HasColumnName("action_class").HasConversion<string>().HasMaxLength(30);
        tool.Property(item => item.ParametersSchemaJson).HasColumnName("parameters_schema_json").HasColumnType("text");
        tool.Property(item => item.McpServerId).HasColumnName("mcp_server_id");
        tool.Property(item => item.RemoteName).HasColumnName("remote_name").HasMaxLength(200);
        tool.Property(item => item.TargetHostArgument).HasColumnName("target_host_argument").HasMaxLength(100);
        tool.Property(item => item.TargetPortArgument).HasColumnName("target_port_argument").HasMaxLength(100);
        tool.Property(item => item.IsEnabled).HasColumnName("is_enabled");
        tool.Property(item => item.Revision).HasColumnName("revision");
        tool.Property(item => item.ApprovedBy).HasColumnName("approved_by").HasMaxLength(200);
        tool.Property(item => item.ApprovedAtUtc).HasColumnName("approved_at_utc");
        tool.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        tool.HasIndex(item => new { item.TenantId, item.Name, item.Version })
            .IsUnique()
            .HasDatabaseName("ux_tool_definitions_tenant_name_version");

        var allowlist = modelBuilder.Entity<ToolAllowlistRecord>();
        allowlist.ToTable("engagement_tool_allowlist");
        allowlist.HasKey(item => new { item.TenantId, item.EngagementId, item.ToolId });
        allowlist.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        allowlist.Property(item => item.EngagementId).HasColumnName("engagement_id");
        allowlist.Property(item => item.ToolId).HasColumnName("tool_id");
        allowlist.Property(item => item.ToolVersion).HasColumnName("tool_version");
        allowlist.Property(item => item.IsEnabled).HasColumnName("is_enabled");
        allowlist.Property(item => item.Revision).HasColumnName("revision");
        allowlist.Property(item => item.ApprovedBy).HasColumnName("approved_by").HasMaxLength(200);
        allowlist.Property(item => item.ApprovedAtUtc).HasColumnName("approved_at_utc");
    }

    private static void ConfigurePlanner(ModelBuilder modelBuilder)
    {
        var plan = modelBuilder.Entity<PlanRecord>();
        plan.ToTable("plans");
        plan.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        plan.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        plan.Property(item => item.EngagementId).HasColumnName("engagement_id");
        plan.Property(item => item.Id).HasColumnName("id");
        plan.Property(item => item.PlanKey).HasColumnName("plan_key").HasMaxLength(300);
        plan.Property(item => item.Goal).HasColumnName("goal").HasMaxLength(1000);
        plan.Property(item => item.GraphVersion).HasColumnName("graph_version").HasMaxLength(100);
        plan.Property(item => item.Rationale).HasColumnName("rationale").HasMaxLength(2000);
        plan.Property(item => item.ModelProvider).HasColumnName("model_provider").HasMaxLength(100);
        plan.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        plan.HasIndex(item => new { item.TenantId, item.EngagementId, item.PlanKey })
            .IsUnique()
            .HasDatabaseName("ux_plans_tenant_key");

        var intent = modelBuilder.Entity<IntentRecord>();
        intent.ToTable("intents");
        intent.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        intent.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        intent.Property(item => item.EngagementId).HasColumnName("engagement_id");
        intent.Property(item => item.Id).HasColumnName("id");
        intent.Property(item => item.PlanId).HasColumnName("plan_id");
        intent.Property(item => item.DedupKey).HasColumnName("dedup_key").HasMaxLength(64);
        intent.Property(item => item.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(20);
        intent.Property(item => item.Goal).HasColumnName("goal").HasMaxLength(1000);
        intent.Property(item => item.TargetHost).HasColumnName("target_host").HasMaxLength(253);
        intent.Property(item => item.TargetPort).HasColumnName("target_port");
        intent.Property(item => item.ActionName).HasColumnName("action_name").HasMaxLength(200);
        intent.Property(item => item.ActionClass).HasColumnName("action_class").HasConversion<string>().HasMaxLength(30);
        intent.Property(item => item.Rationale).HasColumnName("rationale").HasMaxLength(1000);
        intent.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        intent.Property(item => item.PolicyOutcome)
            .HasColumnName("policy_outcome")
            .HasConversion<string>()
            .HasMaxLength(30);
        intent.Property(item => item.Attempts).HasColumnName("attempts");
        intent.Property(item => item.ClaimedBy).HasColumnName("claimed_by").HasMaxLength(200);
        intent.Property(item => item.ClaimedAtUtc).HasColumnName("claimed_at_utc");
        intent.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        intent.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
        intent.Property(item => item.Revision).HasColumnName("revision").IsConcurrencyToken();
        intent.HasIndex(item => new { item.TenantId, item.EngagementId, item.DedupKey })
            .IsUnique()
            .HasDatabaseName("ux_intents_tenant_dedup");
        intent.HasIndex(item => new { item.TenantId, item.EngagementId, item.Status })
            .HasDatabaseName("ix_intents_tenant_status");
    }

    private static void ConfigureTraces(ModelBuilder modelBuilder)
    {
        var trace = modelBuilder.Entity<ExecutionTraceRecord>();
        trace.ToTable("execution_traces");
        trace.HasKey(item => new { item.TenantId, item.EngagementId, item.Id });
        trace.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        trace.Property(item => item.EngagementId).HasColumnName("engagement_id");
        trace.Property(item => item.Id).HasColumnName("id");
        trace.Property(item => item.IntentId).HasColumnName("intent_id");
        trace.Property(item => item.WorkerId).HasColumnName("worker_id").HasMaxLength(200);
        trace.Property(item => item.ToolName).HasColumnName("tool_name").HasMaxLength(200);
        trace.Property(item => item.Source).HasColumnName("source").HasConversion<string>().HasMaxLength(20);
        trace.Property(item => item.Outcome).HasColumnName("outcome").HasConversion<string>().HasMaxLength(20);
        trace.Property(item => item.Content).HasColumnName("content").HasColumnType("text");
        trace.Property(item => item.Provenance).HasColumnName("provenance").HasMaxLength(1000);
        trace.Property(item => item.Truncated).HasColumnName("truncated");
        trace.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        trace.Property(item => item.ExpiresAtUtc).HasColumnName("expires_at_utc");
        trace.HasIndex(item => new { item.TenantId, item.EngagementId, item.CreatedAtUtc })
            .HasDatabaseName("ix_execution_traces_engagement_created");
        trace.HasIndex(item => new { item.TenantId, item.EngagementId, item.IntentId })
            .HasDatabaseName("ix_execution_traces_intent");
    }

    private static void ConfigureRateLimits(ModelBuilder modelBuilder)
    {
        var counter = modelBuilder.Entity<RateLimitCounterRecord>();
        counter.ToTable("rate_limit_counters");
        counter.HasKey(item => new { item.TenantId, item.EngagementId, item.Bucket, item.Name });
        counter.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        counter.Property(item => item.EngagementId).HasColumnName("engagement_id");
        counter.Property(item => item.Bucket).HasColumnName("bucket").HasMaxLength(100);
        counter.Property(item => item.Name).HasColumnName("name").HasMaxLength(100);
        counter.Property(item => item.WindowStartUtc).HasColumnName("window_start_utc");
        counter.Property(item => item.Count).HasColumnName("count");
    }

    private static void ConfigureAuditEntries(ModelBuilder modelBuilder)
    {
        var audit = modelBuilder.Entity<AuditEntryRecord>();
        audit.ToTable("audit_entries");
        audit.HasKey(entry => new { entry.TenantId, entry.Sequence });
        audit.Property(entry => entry.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        audit.Property(entry => entry.Sequence)
            .HasColumnName("sequence");
        audit.Property(entry => entry.EngagementId)
            .HasColumnName("engagement_id")
            .HasMaxLength(100);
        audit.Property(entry => entry.ActorId)
            .HasColumnName("actor_id")
            .HasMaxLength(200);
        audit.Property(entry => entry.ActorCategory)
            .HasColumnName("actor_category")
            .HasConversion<string>()
            .HasMaxLength(20);
        audit.Property(entry => entry.Action)
            .HasColumnName("action")
            .HasMaxLength(200);
        audit.Property(entry => entry.OccurredAtUtc)
            .HasColumnName("occurred_at_utc");
        audit.Property(entry => entry.CorrelationId)
            .HasColumnName("correlation_id")
            .HasMaxLength(200);
        audit.Property(entry => entry.Outcome)
            .HasColumnName("outcome")
            .HasConversion<string>()
            .HasMaxLength(20);
        audit.Property(entry => entry.Reason)
            .HasColumnName("reason")
            .HasMaxLength(2000);
        audit.Property(entry => entry.PreviousHash)
            .HasColumnName("previous_hash")
            .HasMaxLength(64);
        audit.Property(entry => entry.EntryHash)
            .HasColumnName("entry_hash")
            .HasMaxLength(64);
        audit.HasIndex(entry => entry.EngagementId)
            .HasDatabaseName("ix_audit_entries_engagement");
        audit.HasIndex(entry => new { entry.TenantId, entry.EntryHash })
            .IsUnique()
            .HasDatabaseName("ux_audit_entries_tenant_hash");
    }

    private static void ConfigureEvidence(ModelBuilder modelBuilder)
    {
        var record = modelBuilder.Entity<EvidenceRecordRecord>();
        record.ToTable("evidence_records");
        record.HasKey(item => new { item.TenantId, item.Id });
        record.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        record.Property(item => item.Id).HasColumnName("id");
        record.Property(item => item.EngagementId).HasColumnName("engagement_id");
        record.Property(item => item.WorkerId).HasColumnName("worker_id").HasMaxLength(200);
        record.Property(item => item.ToolId).HasColumnName("tool_id");
        record.Property(item => item.ToolName).HasColumnName("tool_name").HasMaxLength(200);
        record.Property(item => item.ToolVersion).HasColumnName("tool_version");
        record.Property(item => item.ActionName).HasColumnName("action_name").HasMaxLength(200);
        record.Property(item => item.CorrelationId).HasColumnName("correlation_id").HasMaxLength(200);
        record.Property(item => item.TargetHost).HasColumnName("target_host").HasMaxLength(253);
        record.Property(item => item.TargetPort).HasColumnName("target_port");
        record.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        record.Property(item => item.FailureReason).HasColumnName("failure_reason").HasMaxLength(2000);
        record.Property(item => item.RequestContentType).HasColumnName("request_content_type").HasMaxLength(200);
        record.Property(item => item.RequestSha256).HasColumnName("request_sha256").HasMaxLength(64);
        record.Property(item => item.RequestLength).HasColumnName("request_length");
        record.Property(item => item.RequestKeyId).HasColumnName("request_key_id").HasMaxLength(100);
        record.Property(item => item.RequestStatus).HasColumnName("request_status").HasConversion<string>().HasMaxLength(20);
        record.Property(item => item.RequestRedactionSummary).HasColumnName("request_redaction_summary").HasMaxLength(500);
        record.Property(item => item.ResponseContentType).HasColumnName("response_content_type").HasMaxLength(200);
        record.Property(item => item.ResponseSha256).HasColumnName("response_sha256").HasMaxLength(64);
        record.Property(item => item.ResponseLength).HasColumnName("response_length");
        record.Property(item => item.ResponseKeyId).HasColumnName("response_key_id").HasMaxLength(100);
        record.Property(item => item.ResponseStatus).HasColumnName("response_status").HasConversion<string>().HasMaxLength(20);
        record.Property(item => item.ResponseRedactionSummary).HasColumnName("response_redaction_summary").HasMaxLength(500);
        record.Property(item => item.LabelsJson).HasColumnName("labels_json").HasColumnType("text");
        record.Property(item => item.CapturedAtUtc).HasColumnName("captured_at_utc");
        record.HasIndex(item => new { item.TenantId, item.EngagementId, item.CapturedAtUtc })
            .HasDatabaseName("ix_evidence_records_tenant_engagement_time");

        var blob = modelBuilder.Entity<EvidenceBlobRecord>();
        blob.ToTable("evidence_blobs");
        blob.HasKey(item => new { item.TenantId, item.Sha256 });
        blob.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        blob.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64);
        blob.Property(item => item.Ciphertext).HasColumnName("ciphertext").HasColumnType("bytea");
        blob.Property(item => item.KeyId).HasColumnName("key_id").HasMaxLength(100);
        blob.Property(item => item.PlaintextLength).HasColumnName("plaintext_length");
        blob.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
    }

    private static void ConfigureFindings(ModelBuilder modelBuilder)
    {
        var finding = modelBuilder.Entity<FindingRecord>();
        finding.ToTable("findings");
        finding.HasKey(item => new { item.TenantId, item.Id });
        finding.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        finding.Property(item => item.Id).HasColumnName("id");
        finding.Property(item => item.EngagementId).HasColumnName("engagement_id");
        finding.Property(item => item.Title).HasColumnName("title").HasMaxLength(300);
        finding.Property(item => item.Summary).HasColumnName("summary").HasMaxLength(8000);
        finding.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        finding.Property(item => item.CvssV4Vector).HasColumnName("cvss_v4_vector").HasMaxLength(500);
        finding.Property(item => item.CvssScore).HasColumnName("cvss_score").HasPrecision(3, 1);
        finding.Property(item => item.SeveritySource).HasColumnName("severity_source").HasConversion<string>().HasMaxLength(20);
        finding.Property(item => item.SeverityReviewedBy).HasColumnName("severity_reviewed_by").HasMaxLength(200);
        finding.Property(item => item.CweId).HasColumnName("cwe_id").HasMaxLength(20);
        finding.Property(item => item.AffectedHost).HasColumnName("affected_host").HasMaxLength(253);
        finding.Property(item => item.AffectedPort).HasColumnName("affected_port");
        finding.Property(item => item.SourceKind).HasColumnName("source_kind").HasConversion<string>().HasMaxLength(30);
        finding.Property(item => item.SourceReference).HasColumnName("source_reference").HasMaxLength(500);
        finding.Property(item => item.OriginalClaim).HasColumnName("original_claim").HasMaxLength(8000);
        finding.Property(item => item.CreatedBy).HasColumnName("created_by").HasMaxLength(200);
        finding.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        finding.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
        finding.Property(item => item.VerifiedBy).HasColumnName("verified_by").HasMaxLength(200);
        finding.Property(item => item.VerifiedAtUtc).HasColumnName("verified_at_utc");
        finding.Property(item => item.Revision).HasColumnName("revision").IsConcurrencyToken();
        finding.HasIndex(item => new { item.TenantId, item.EngagementId, item.Status })
            .HasDatabaseName("ix_findings_tenant_engagement_status");

        var evidence = modelBuilder.Entity<FindingEvidenceRecord>();
        evidence.ToTable("finding_evidence");
        evidence.HasKey(item => new { item.TenantId, item.FindingId, item.EvidenceId, item.Direction });
        evidence.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        evidence.Property(item => item.FindingId).HasColumnName("finding_id");
        evidence.Property(item => item.EvidenceId).HasColumnName("evidence_id");
        evidence.Property(item => item.Direction).HasColumnName("direction").HasConversion<string>().HasMaxLength(20);
        evidence.Property(item => item.Sha256).HasColumnName("sha256").HasMaxLength(64);
        evidence.Property(item => item.Quote).HasColumnName("quote").HasMaxLength(2000);

        var transition = modelBuilder.Entity<FindingTransitionRecord>();
        transition.ToTable("finding_transitions");
        transition.HasKey(item => new { item.TenantId, item.Id });
        transition.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        transition.Property(item => item.Id).HasColumnName("id");
        transition.Property(item => item.FindingId).HasColumnName("finding_id");
        transition.Property(item => item.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(30);
        transition.Property(item => item.FromStatus).HasColumnName("from_status").HasConversion<string>().HasMaxLength(20);
        transition.Property(item => item.ToStatus).HasColumnName("to_status").HasConversion<string>().HasMaxLength(20);
        transition.Property(item => item.ActorId).HasColumnName("actor_id").HasMaxLength(200);
        transition.Property(item => item.OccurredAtUtc).HasColumnName("occurred_at_utc");
        transition.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(2000);
        transition.Property(item => item.EvidenceReference).HasColumnName("evidence_reference").HasMaxLength(200);
        transition.Property(item => item.Detail).HasColumnName("detail").HasMaxLength(2000);
        transition.HasIndex(item => new { item.TenantId, item.FindingId, item.OccurredAtUtc })
            .HasDatabaseName("ix_finding_transitions_tenant_finding_time");

        var retest = modelBuilder.Entity<FindingRetestRecord>();
        retest.ToTable("finding_retests");
        retest.HasKey(item => new { item.TenantId, item.Id });
        retest.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        retest.Property(item => item.Id).HasColumnName("id");
        retest.Property(item => item.FindingId).HasColumnName("finding_id");
        retest.Property(item => item.Result).HasColumnName("result").HasConversion<string>().HasMaxLength(30);
        retest.Property(item => item.RetestedAtUtc).HasColumnName("retested_at_utc");
        retest.Property(item => item.RoeReference).HasColumnName("roe_reference").HasMaxLength(200);
        retest.Property(item => item.Method).HasColumnName("method").HasMaxLength(300);
        retest.Property(item => item.ToolVersion).HasColumnName("tool_version");
        retest.Property(item => item.ActorId).HasColumnName("actor_id").HasMaxLength(200);
        retest.Property(item => item.Notes).HasColumnName("notes").HasMaxLength(4000);
        retest.Property(item => item.EvidenceId).HasColumnName("evidence_id");
        retest.Property(item => item.EvidenceDirection).HasColumnName("evidence_direction").HasConversion<string>().HasMaxLength(20);
        retest.Property(item => item.EvidenceSha256).HasColumnName("evidence_sha256").HasMaxLength(64);
        retest.Property(item => item.EvidenceQuote).HasColumnName("evidence_quote").HasMaxLength(2000);
        retest.HasIndex(item => new { item.TenantId, item.FindingId, item.RetestedAtUtc })
            .HasDatabaseName("ix_finding_retests_tenant_finding_time");

        var session = modelBuilder.Entity<BrowserCaptureSessionRecord>();
        session.ToTable("browser_capture_sessions");
        session.HasKey(item => new { item.TenantId, item.Id });
        session.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        session.Property(item => item.Id).HasColumnName("id");
        session.Property(item => item.EngagementId).HasColumnName("engagement_id");
        session.Property(item => item.TargetHost).HasColumnName("target_host").HasMaxLength(253);
        session.Property(item => item.TargetPort).HasColumnName("target_port");
        session.Property(item => item.State).HasColumnName("state").HasConversion<string>().HasMaxLength(20);
        session.Property(item => item.StartedBy).HasColumnName("started_by").HasMaxLength(200);
        session.Property(item => item.StartedAtUtc).HasColumnName("started_at_utc");
        session.Property(item => item.StoppedBy).HasColumnName("stopped_by").HasMaxLength(200);
        session.Property(item => item.StoppedAtUtc).HasColumnName("stopped_at_utc");
        session.Property(item => item.StopReason).HasColumnName("stop_reason").HasMaxLength(2000);
        session.Property(item => item.Revision).HasColumnName("revision").IsConcurrencyToken();
        session.HasIndex(item => new { item.TenantId, item.EngagementId, item.State })
            .HasDatabaseName("ix_browser_capture_sessions_tenant_engagement_state");
    }

    private static void ConfigureAuthSessions(ModelBuilder modelBuilder)
    {
        var auth = modelBuilder.Entity<AuthSessionRecord>();
        auth.ToTable("auth_sessions");
        auth.HasKey(item => item.SessionHash);
        auth.Property(item => item.SessionHash).HasColumnName("session_hash").HasMaxLength(64);
        auth.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        auth.Property(item => item.Subject).HasColumnName("subject").HasMaxLength(255);
        auth.Property(item => item.RolesJson).HasColumnName("roles_json").HasColumnType("text");
        auth.Property(item => item.DisplayName).HasColumnName("display_name").HasMaxLength(255);
        auth.Property(item => item.IssuedAtUtc).HasColumnName("issued_at_utc");
        auth.Property(item => item.ExpiresAtUtc).HasColumnName("expires_at_utc");
        auth.Property(item => item.RevokedAtUtc).HasColumnName("revoked_at_utc");
        auth.Property(item => item.LastSeenAtUtc).HasColumnName("last_seen_at_utc");
        auth.HasIndex(item => new { item.TenantId, item.ExpiresAtUtc })
            .HasDatabaseName("ix_auth_sessions_tenant_expiry");
    }

    private static void ConfigureAgentCredentials(ModelBuilder modelBuilder)
    {
        var credential = modelBuilder.Entity<AgentCredentialRecord>();
        credential.ToTable("agent_credentials");
        credential.HasKey(item => new { item.TenantId, item.Id });
        credential.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        credential.Property(item => item.Id).HasColumnName("id");
        credential.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
        credential.Property(item => item.KeyHash).HasColumnName("key_hash").HasMaxLength(64);
        credential.Property(item => item.CapabilitiesJson).HasColumnName("capabilities_json").HasColumnType("text");
        credential.Property(item => item.ExpiresAtUtc).HasColumnName("expires_at_utc");
        credential.Property(item => item.RevokedAtUtc).HasColumnName("revoked_at_utc");
        credential.Property(item => item.CreatedBy).HasColumnName("created_by").HasMaxLength(255);
        credential.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        credential.Property(item => item.LastUsedAtUtc).HasColumnName("last_used_at_utc");
        credential.HasIndex(item => item.KeyHash)
            .HasDatabaseName("ix_agent_credentials_key_hash")
            .IsUnique();
    }

    private void ApplyTenantFilters(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var tenantProperty = entityType.ClrType.GetProperty("TenantId");
            if (tenantProperty?.PropertyType != typeof(string))
            {
                continue;
            }

            var parameter = System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "entity");
            var tenantValue = System.Linq.Expressions.Expression.Call(
                typeof(EF),
                nameof(EF.Property),
                [typeof(string)],
                parameter,
                System.Linq.Expressions.Expression.Constant("TenantId"));
            var current = System.Linq.Expressions.Expression.Property(
                System.Linq.Expressions.Expression.Constant(this),
                nameof(CurrentTenantId));
            var unset = System.Linq.Expressions.Expression.Equal(
                current,
                System.Linq.Expressions.Expression.Constant(null, typeof(string)));
            var matches = System.Linq.Expressions.Expression.Equal(tenantValue, current);
            var body = System.Linq.Expressions.Expression.OrElse(unset, matches);
            modelBuilder.Entity(entityType.ClrType).HasQueryFilter(
                System.Linq.Expressions.Expression.Lambda(body, parameter));
        }

        // Global kill-switch state is intentionally visible to every tenant.
        modelBuilder.Entity<StopStateRecord>().HasQueryFilter(
            state => CurrentTenantId == null
                || state.TenantId == CurrentTenantId
                || state.TenantId == Trex.Domain.Governance.StopState.GlobalTenantId);
    }

    private static void ConfigureSecrets(ModelBuilder modelBuilder)
    {
        var secret = modelBuilder.Entity<SecretRecord>();
        secret.ToTable("secrets");
        secret.HasKey(item => new { item.TenantId, item.Name });
        secret.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        secret.Property(item => item.Name).HasColumnName("name").HasMaxLength(200);
        secret.Property(item => item.EnvelopeJson).HasColumnName("envelope_json").HasColumnType("text");
        secret.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
    }

    private static void ConfigureRetention(ModelBuilder modelBuilder)
    {
        var policy = modelBuilder.Entity<RetentionPolicyRecord>();
        policy.ToTable("retention_policies");
        policy.HasKey(item => item.TenantId);
        policy.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        policy.Property(item => item.EvidenceDays).HasColumnName("evidence_days");
        policy.Property(item => item.FindingsDays).HasColumnName("findings_days");
        policy.Property(item => item.EngagementsDays).HasColumnName("engagements_days");
        policy.Property(item => item.UpdatedAtUtc).HasColumnName("updated_at_utc");
        policy.Property(item => item.UpdatedBy).HasColumnName("updated_by").HasMaxLength(200);

        var hold = modelBuilder.Entity<LegalHoldRecord>();
        hold.ToTable("legal_holds");
        hold.HasKey(item => new { item.TenantId, item.Id });
        hold.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        hold.Property(item => item.Id).HasColumnName("id");
        hold.Property(item => item.Scope).HasColumnName("scope").HasConversion<string>().HasMaxLength(20);
        hold.Property(item => item.EngagementId).HasColumnName("engagement_id");
        hold.Property(item => item.Reason).HasColumnName("reason").HasMaxLength(2000);
        hold.Property(item => item.PlacedBy).HasColumnName("placed_by").HasMaxLength(200);
        hold.Property(item => item.PlacedAtUtc).HasColumnName("placed_at_utc");
        hold.Property(item => item.ReleasedBy).HasColumnName("released_by").HasMaxLength(200);
        hold.Property(item => item.ReleasedAtUtc).HasColumnName("released_at_utc");
        hold.HasIndex(item => new { item.TenantId, item.Scope })
            .HasDatabaseName("ix_legal_holds_tenant_scope");
    }

    private static void ConfigureArchives(ModelBuilder modelBuilder)
    {
        var archive = modelBuilder.Entity<EngagementArchiveRecord>();
        archive.ToTable("engagement_archives");
        archive.HasKey(item => new { item.TenantId, item.Id });
        archive.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        archive.Property(item => item.Id).HasColumnName("id");
        archive.Property(item => item.EngagementId).HasColumnName("engagement_id");
        archive.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        archive.Property(item => item.StoragePath).HasColumnName("storage_path").HasMaxLength(500);
        archive.Property(item => item.CiphertextSha256).HasColumnName("ciphertext_sha256").HasMaxLength(64);
        archive.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
        archive.Property(item => item.VerifiedAtUtc).HasColumnName("verified_at_utc");
        archive.Property(item => item.RestoredAtUtc).HasColumnName("restored_at_utc");
        archive.Property(item => item.RestoredEngagementId).HasColumnName("restored_engagement_id");
        archive.Property(item => item.FailureReason).HasColumnName("failure_reason").HasMaxLength(2000);
        archive.HasIndex(item => new { item.TenantId, item.EngagementId })
            .HasDatabaseName("ix_engagement_archives_tenant_engagement");
    }

    private static void ConfigureIntegrations(ModelBuilder modelBuilder)
    {
        var connection = modelBuilder.Entity<TicketConnectionRecord>();
        connection.ToTable("ticket_connections");
        connection.HasKey(item => new { item.TenantId, item.Provider });
        connection.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        connection.Property(item => item.Provider).HasColumnName("provider").HasConversion<string>().HasMaxLength(20);
        connection.Property(item => item.BaseUrl).HasColumnName("base_url").HasMaxLength(500);
        connection.Property(item => item.ProjectKey).HasColumnName("project_key").HasMaxLength(100);
        connection.Property(item => item.TokenSecretName).HasColumnName("token_secret_name").HasMaxLength(200);
        connection.Property(item => item.IsEnabled).HasColumnName("is_enabled");

        var link = modelBuilder.Entity<TicketLinkRecord>();
        link.ToTable("ticket_links");
        link.HasKey(item => new { item.TenantId, item.FindingId, item.Provider });
        link.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        link.Property(item => item.FindingId).HasColumnName("finding_id");
        link.Property(item => item.Provider).HasColumnName("provider").HasConversion<string>().HasMaxLength(20);
        link.Property(item => item.ExternalId).HasColumnName("external_id").HasMaxLength(200);
        link.Property(item => item.Url).HasColumnName("url").HasMaxLength(1000);
        link.Property(item => item.CreatedAtUtc).HasColumnName("created_at_utc");
    }

    private static void ConfigureSiem(ModelBuilder modelBuilder)
    {
        var siem = modelBuilder.Entity<SiemConfigurationRecord>();
        siem.ToTable("siem_configs");
        siem.HasKey(item => item.TenantId);
        siem.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        siem.Property(item => item.IsEnabled).HasColumnName("is_enabled");
        siem.Property(item => item.Format).HasColumnName("format").HasConversion<string>().HasMaxLength(20);
        siem.Property(item => item.Endpoint).HasColumnName("endpoint").HasMaxLength(500);
        siem.Property(item => item.TokenSecretName).HasColumnName("token_secret_name").HasMaxLength(200);
    }

    private static void ConfigureWebhooks(ModelBuilder modelBuilder)
    {
        var webhook = modelBuilder.Entity<WebhookSubscriptionRecord>();
        webhook.ToTable("webhook_subscriptions");
        webhook.HasKey(item => new { item.TenantId, item.Id });
        webhook.Property(item => item.TenantId).HasColumnName("tenant_id").HasMaxLength(64);
        webhook.Property(item => item.Id).HasColumnName("id");
        webhook.Property(item => item.Url).HasColumnName("url").HasMaxLength(1000);
        webhook.Property(item => item.SecretName).HasColumnName("secret_name").HasMaxLength(200);
        webhook.Property(item => item.EventsJson).HasColumnName("events_json").HasColumnType("text");
        webhook.Property(item => item.IsEnabled).HasColumnName("is_enabled");
    }
}