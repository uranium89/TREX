using Trex.Domain.Engagements;

namespace Trex.Application.Governance.Contracts;

public sealed record TestAssetView(
    Guid Id,
    string Label,
    string AssetType,
    string TargetGateStatus,
    string Coverage,
    DateTimeOffset DiscoveredAtUtc);

public sealed record EngagementCategoryView(Guid Id, string Name, string ColorHex);

public sealed record EngagementWorkspaceRow(
    Guid Id,
    string Name,
    EngagementState State,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string? Description,
    string? Goal,
    Guid? CategoryId,
    string? CategoryName,
    string? CategoryColorHex,
    bool IsStarred,
    int CompletedGoals,
    int TotalGoals,
    int CriticalCount,
    int HighCount,
    int MediumCount,
    int LowCount,
    bool IsArchived,
    string? TargetUrl = null);

public sealed record EngagementWorkspacePage(
    IReadOnlyList<EngagementWorkspaceRow> Items,
    int Page,
    int PageSize,
    int Total);

public sealed record EngagementListQuery(
    bool Archived = false,
    string? Q = null,
    EngagementState? Status = null,
    Guid? CategoryId = null,
    int Page = 1,
    int PageSize = 20);

public sealed record CreateWorkspaceEngagementRequest(
    string Name,
    string? Description = null,
    string? Goal = null,
    Guid? CategoryId = null,
    Guid? TemplateId = null);

/// <summary>Web assessment depth. Neither profile may ever include intrusive or destructive classes.</summary>
public enum WebAssessmentProfile
{
    PassiveRecon = 0,
    StandardWebAssessment = 1
}

public sealed record CreateUrlEngagementRequest(
    string TargetUrl,
    string? Name,
    string AuthorizingParty,
    string DocumentHash,
    string SignatureMetadata,
    DateTimeOffset ValidFromUtc,
    DateTimeOffset ValidUntilUtc,
    string TimeZoneId,
    WebAssessmentProfile Profile = WebAssessmentProfile.StandardWebAssessment,
    bool IncludeSubdomains = false,
    Guid? CategoryId = null,
    Guid? TemplateId = null);

public sealed record UrlEngagementSetupResponse(
    EngagementWorkspaceRow Engagement,
    RoeSummary DraftRoe,
    ActionPolicySummary ActionPolicy,
    string NormalizedTargetUrl,
    string TargetHost,
    int TargetPort,
    string NextRequiredAction);

public sealed record UpdateEngagementMetadataRequest(
    string? Description,
    string? Goal,
    Guid? CategoryId);

public sealed record ConcurrencySettingsView(int MaxConcurrentWorkers);

public sealed record CreateCategoryRequest(string Name, string ColorHex);

public sealed record EngagementArchiveSummary(
    Guid Id,
    Guid EngagementId,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? RestoredAtUtc,
    Guid? RestoredEngagementId,
    string? FailureReason);

public sealed record ArchiveRestoreResponse(
    Guid ArchiveId,
    Guid EngagementId,
    bool AlreadyRestored);

public interface IEngagementWorkspaceService
{
    Task<EngagementWorkspacePage> ListAsync(
        string tenantId,
        EngagementListQuery query,
        CancellationToken cancellationToken = default);

    Task<EngagementWorkspaceRow> CreateAsync(
        string tenantId,
        string actorId,
        CreateWorkspaceEngagementRequest request,
        string correlationId,
        CancellationToken cancellationToken = default);

    Task<EngagementWorkspaceRow?> UpdateMetadataAsync(
        string tenantId,
        string actorId,
        Guid engagementId,
        UpdateEngagementMetadataRequest request,
        CancellationToken cancellationToken = default);

    Task<EngagementWorkspaceRow?> ToggleStarAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EngagementCategoryView>> ListCategoriesAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<EngagementCategoryView> CreateCategoryAsync(
        string tenantId,
        CreateCategoryRequest request,
        CancellationToken cancellationToken = default);

    Task<EngagementCategoryView?> UpdateCategoryAsync(
        string tenantId,
        Guid categoryId,
        CreateCategoryRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteCategoryAsync(
        string tenantId,
        Guid categoryId,
        CancellationToken cancellationToken = default);

    Task<ConcurrencySettingsView> GetConcurrencyAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task<ConcurrencySettingsView> SetConcurrencyAsync(
        string tenantId,
        int maxConcurrentWorkers,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EngagementArchiveSummary>> ListArchivesAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    /// <summary>Stores the normalized target URL of a URL-staged assessment.</summary>
    Task<EngagementWorkspaceRow> AttachTargetUrlAsync(
        string tenantId,
        Guid engagementId,
        string targetUrl,
        CancellationToken cancellationToken = default);

    Task<string?> GetTargetUrlAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);
}