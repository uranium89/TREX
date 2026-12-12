using Trex.Application.Engagements;

namespace Trex.Application.Graph;

public sealed record AssetSyncItem(
    string Kind,
    string Value,
    bool IsNew = true,
    string? ParentValue = null);

public sealed record AssetSyncPreviewRequest(
    string? Payload = null,
    string? Format = null,
    string? ConnectorUrl = null,
    Guid? EngagementId = null);

public sealed record AssetSyncPreviewResult(
    int NewAssetsCount,
    int DuplicateSkippedCount,
    IReadOnlyList<AssetSyncItem> Items);

public sealed record AssetSyncImportRequest(IReadOnlyList<AssetSyncItem> Items);

public sealed record AssetSyncStageRequest(
    Guid EngagementId,
    IReadOnlyList<AssetSyncItem> Items,
    string AuthorizingParty);

public sealed record AssetSyncStageResult(
    Guid EngagementId,
    int RoeVersion,
    int RuleCount);

public sealed record AssetSyncHistoryItem(
    long Sequence,
    DateTimeOffset OccurredAtUtc,
    string ActorId,
    string? Reason);

public interface IAssetSyncService
{
    Task<AssetSyncPreviewResult> PreviewAsync(
        string tenantId,
        string payload,
        CancellationToken cancellationToken = default);

    Task<AssetSyncPreviewResult> ImportAsync(
        string tenantId,
        ActorContext actor,
        IReadOnlyList<AssetSyncItem> items,
        string correlationId,
        CancellationToken cancellationToken = default);

    Task<AssetSyncStageResult> StageDraftRoeAsync(
        string tenantId,
        ActorContext actor,
        AssetSyncStageRequest request,
        string correlationId,
        CancellationToken cancellationToken = default);
}