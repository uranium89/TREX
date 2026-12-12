using System.Globalization;

using Microsoft.EntityFrameworkCore;

using Trex.Application.SystemSettings;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.SystemSettings;

public sealed class EfSystemSettingsService(TrexDbContext dbContext, TimeProvider timeProvider)
    : ISystemSettingsService
{
    public const string ConcurrencyKey = "operations.max_concurrent_workers";
    public const string NoiseProfileKey = "operations.noise_profile";
    public const string TaskTokenBudgetKey = "budgets.default_task_tokens";
    public const string TaskTurnBudgetKey = "budgets.default_task_turns";
    public const string IntentTokenBudgetKey = "budgets.default_intent_tokens";
    public const string IntentTurnBudgetKey = "budgets.default_intent_turns";
    public const string RetentionDaysKey = "retention.default_days";

    public async Task<SystemSettingsView> GetAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var settings = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(setting => setting.TenantId == tenantId)
            .ToDictionaryAsync(setting => setting.Key, setting => setting.Value, cancellationToken)
            .ConfigureAwait(false);

        return new SystemSettingsView(
            ReadInt(settings, ConcurrencyKey, 4),
            ReadString(settings, NoiseProfileKey, "Balanced"),
            ReadLong(settings, TaskTokenBudgetKey, 200_000),
            ReadInt(settings, TaskTurnBudgetKey, 100),
            ReadLong(settings, IntentTokenBudgetKey, 20_000),
            ReadInt(settings, IntentTurnBudgetKey, 10),
            ReadInt(settings, RetentionDaysKey, 365));
    }

    public async Task<SystemSettingsView> SetAsync(
        string tenantId,
        UpdateSystemSettingsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.DefaultMaxConcurrentWorkers is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request), "Concurrency must be between 1 and 100.");
        }

        var profile = request.NoiseProfile.Trim();
        if (profile is not ("Quiet" or "Balanced" or "Aggressive"))
        {
            throw new ArgumentException(
                "Noise profile must be Quiet, Balanced, or Aggressive.", nameof(request));
        }

        if (request.DefaultTaskTokenBudget < 1
            || request.DefaultTaskTurnBudget < 1
            || request.DefaultIntentTokenBudget < 1
            || request.DefaultIntentTurnBudget < 1
            || request.DefaultRetentionDays is < 1 or > 3650)
        {
            throw new ArgumentException("Budgets and retention must be positive.", nameof(request));
        }

        await UpsertAsync(tenantId, ConcurrencyKey,
            request.DefaultMaxConcurrentWorkers.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, NoiseProfileKey, profile, cancellationToken);
        await UpsertAsync(tenantId, TaskTokenBudgetKey,
            request.DefaultTaskTokenBudget.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, TaskTurnBudgetKey,
            request.DefaultTaskTurnBudget.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, IntentTokenBudgetKey,
            request.DefaultIntentTokenBudget.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, IntentTurnBudgetKey,
            request.DefaultIntentTurnBudget.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, RetentionDaysKey,
            request.DefaultRetentionDays.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await GetAsync(tenantId, cancellationToken).ConfigureAwait(false);
    }

    private async Task UpsertAsync(
        string tenantId,
        string key,
        string value,
        CancellationToken cancellationToken)
    {
        var setting = await dbContext.SystemSettings
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Key == key,
                cancellationToken)
            .ConfigureAwait(false);
        if (setting is null)
        {
            dbContext.SystemSettings.Add(new SystemSetting(tenantId, key, value, timeProvider.GetUtcNow()));
        }
        else
        {
            setting.Update(value, timeProvider.GetUtcNow());
        }
    }

    private static int ReadInt(Dictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var value)
        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static long ReadLong(Dictionary<string, string> values, string key, long fallback) =>
        values.TryGetValue(key, out var value)
        && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static string ReadString(
        Dictionary<string, string> values,
        string key,
        string fallback) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;
}