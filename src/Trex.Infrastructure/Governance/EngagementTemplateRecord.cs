using System.Text.Json;

using Trex.Domain.Governance;

namespace Trex.Infrastructure.Governance;

/// <summary>EF Core persistence shape for non-authorizing engagement templates.</summary>
public sealed class EngagementTemplateRecord
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string TenantId { get; set; } = string.Empty;

    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Version { get; set; }

    public long Revision { get; set; }

    public string ModesJson { get; set; } = "{}";

    public int? BudgetMaxActions { get; set; }

    public int? BudgetMaxTokens { get; set; }

    public double? BudgetMaxDurationSeconds { get; set; }

    public string RateLimitsJson { get; set; } = "[]";

    public string ToolProfilesJson { get; set; } = "[]";

    public string CreatedBy { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public string UpdatedBy { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public static EngagementTemplateRecord FromDomain(EngagementTemplate template) => new()
    {
        TenantId = template.TenantId,
        Id = template.Id,
        Name = template.Name,
        Version = template.Version,
        Revision = template.Revision,
        ModesJson = ActionPolicySerialization.SerializeModes(template.ActionPolicyDefaults),
        BudgetMaxActions = template.Budget?.MaxActions,
        BudgetMaxTokens = template.Budget?.MaxTokens,
        BudgetMaxDurationSeconds = template.Budget?.MaxDuration.TotalSeconds,
        RateLimitsJson = RoeSerialization.SerializeRateLimits(template.RateLimits),
        ToolProfilesJson = JsonSerializer.Serialize(template.ToolProfiles, JsonOptions),
        CreatedBy = template.CreatedBy,
        CreatedAtUtc = template.CreatedAtUtc,
        UpdatedBy = template.UpdatedBy,
        UpdatedAtUtc = template.UpdatedAtUtc
    };

    public EngagementTemplate ToDomain()
    {
        var budget = BudgetMaxActions is not null
            && BudgetMaxTokens is not null
            && BudgetMaxDurationSeconds is not null
                ? TemplateBudget.Rehydrate(
                    BudgetMaxActions.Value,
                    BudgetMaxTokens.Value,
                    TimeSpan.FromSeconds(BudgetMaxDurationSeconds.Value))
                : null;

        var toolProfiles = JsonSerializer.Deserialize<string[]>(ToolProfilesJson, JsonOptions) ?? [];

        return EngagementTemplate.Rehydrate(
            TenantId,
            Id,
            Name,
            Version,
            Revision,
            ActionPolicySerialization.DeserializeModes(ModesJson),
            budget,
            RoeSerialization.DeserializeRateLimits(RateLimitsJson),
            toolProfiles,
            CreatedBy,
            CreatedAtUtc,
            UpdatedBy,
            UpdatedAtUtc);
    }
}