namespace Trex.Application.SystemSettings;

public sealed record SystemLogEntry(
    long Sequence,
    DateTimeOffset TimestampUtc,
    string Level,
    string Category,
    string Message);

public sealed record SystemSettingsView(
    int DefaultMaxConcurrentWorkers,
    string NoiseProfile,
    long DefaultTaskTokenBudget,
    int DefaultTaskTurnBudget,
    long DefaultIntentTokenBudget,
    int DefaultIntentTurnBudget,
    int DefaultRetentionDays);

public sealed record UpdateSystemSettingsRequest(
    int DefaultMaxConcurrentWorkers,
    string NoiseProfile,
    long DefaultTaskTokenBudget,
    int DefaultTaskTurnBudget,
    long DefaultIntentTokenBudget,
    int DefaultIntentTurnBudget,
    int DefaultRetentionDays);

public sealed record SsrfCheckRequest(string Url);

public sealed record SsrfCheckResult(bool Allowed, string Detail);

public sealed record NotificationChannelView(
    string Kind,
    Guid Id,
    string Name,
    string Target,
    bool Enabled,
    string? SecretReference);

public sealed record NotificationTestResult(string Status, string Detail);

public sealed record NotificationDeliveryView(
    string Kind,
    string Status,
    string Detail,
    DateTimeOffset OccurredAtUtc);

public interface ISystemSettingsService
{
    Task<SystemSettingsView> GetAsync(string tenantId, CancellationToken cancellationToken = default);

    Task<SystemSettingsView> SetAsync(
        string tenantId,
        UpdateSystemSettingsRequest request,
        CancellationToken cancellationToken = default);
}