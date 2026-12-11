using Trex.Domain.Governance;

namespace Trex.Infrastructure.Governance;

/// <summary>EF Core persistence shape for one immutable RoE version.</summary>
public sealed class RulesOfEngagementRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid Id { get; set; }

    public Guid EngagementId { get; set; }

    public int Version { get; set; }

    public int? AmendsVersion { get; set; }

    public RoeStatus Status { get; set; }

    public string AuthorizingParty { get; set; } = string.Empty;

    public string DocumentHash { get; set; } = string.Empty;

    public string SignatureMetadata { get; set; } = string.Empty;

    public DateTimeOffset ValidFromUtc { get; set; }

    public DateTimeOffset ValidUntilUtc { get; set; }

    public string TimeZoneId { get; set; } = string.Empty;

    public string AllowRulesJson { get; set; } = "[]";

    public string DenyRulesJson { get; set; } = "[]";

    public string PermittedActionClassesJson { get; set; } = "[]";

    public string RateLimitsJson { get; set; } = "[]";

    public string CreatedBy { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public string? ApprovedBy { get; set; }

    public DateTimeOffset? ApprovedAtUtc { get; set; }

    public string? ApprovalCorrelationId { get; set; }

    public long Revision { get; set; }

    public static RulesOfEngagementRecord FromDomain(RulesOfEngagement roe) => new()
    {
        TenantId = roe.TenantId,
        Id = roe.Id,
        EngagementId = roe.EngagementId,
        Version = roe.Version,
        AmendsVersion = roe.AmendsVersion,
        Status = roe.Status,
        AuthorizingParty = roe.AuthorizingParty,
        DocumentHash = roe.DocumentHash,
        SignatureMetadata = roe.SignatureMetadata,
        ValidFromUtc = roe.ValidFromUtc,
        ValidUntilUtc = roe.ValidUntilUtc,
        TimeZoneId = roe.TimeZoneId,
        AllowRulesJson = RoeSerialization.SerializeRules(roe.AllowRules),
        DenyRulesJson = RoeSerialization.SerializeRules(roe.DenyRules),
        PermittedActionClassesJson = RoeSerialization.SerializeActions(roe.PermittedActionClasses),
        RateLimitsJson = RoeSerialization.SerializeRateLimits(roe.RateLimits),
        CreatedBy = roe.CreatedBy,
        CreatedAtUtc = roe.CreatedAtUtc,
        ApprovedBy = roe.ApprovedBy,
        ApprovedAtUtc = roe.ApprovedAtUtc,
        ApprovalCorrelationId = roe.ApprovalCorrelationId,
        Revision = roe.Revision
    };

    public RulesOfEngagement ToDomain() => RulesOfEngagement.Rehydrate(
        TenantId,
        Id,
        EngagementId,
        Version,
        AmendsVersion,
        Status,
        AuthorizingParty,
        DocumentHash,
        SignatureMetadata,
        ValidFromUtc,
        ValidUntilUtc,
        TimeZoneId,
        RoeSerialization.DeserializeRules(AllowRulesJson, Trex.Domain.Scope.ScopeListKind.Allow),
        RoeSerialization.DeserializeRules(DenyRulesJson, Trex.Domain.Scope.ScopeListKind.Deny),
        RoeSerialization.DeserializeActions(PermittedActionClassesJson),
        RoeSerialization.DeserializeRateLimits(RateLimitsJson),
        CreatedBy,
        CreatedAtUtc,
        ApprovedBy,
        ApprovedAtUtc,
        ApprovalCorrelationId,
        Revision);
}