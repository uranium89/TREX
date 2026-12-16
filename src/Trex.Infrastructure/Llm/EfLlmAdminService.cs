using System.Globalization;
using System.Text.Json;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

using Trex.Application.Llm;
using Trex.Application.Security;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Llm;

public sealed class EfLlmAdminService(
    TrexDbContext dbContext,
    IDataProtectionProvider protectionProvider,
    TimeProvider timeProvider) : ILlmAdminService
{
    private const string RetryMax = "llm.retry.max";
    private const string RetryBase = "llm.retry.base_delay_ms";
    private const string RetryMaxDelay = "llm.retry.max_delay_ms";
    private const string RetryCircuit = "llm.retry.circuit_break_seconds";
    private const string PoolFailover = "llm.pool.failover_enabled";

    private readonly IDataProtector _protector =
        protectionProvider.CreateProtector("trex.llm.profile-keys.v1");

    public async Task<IReadOnlyList<LlmProfileView>> ListProfilesAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.LlmProfiles
            .AsNoTracking()
            .Where(profile => profile.TenantId == tenantId)
            .OrderBy(profile => profile.Priority)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(ToView).ToArray();
    }

    public async Task<LlmProfileView> CreateProfileAsync(
        string tenantId,
        CreateLlmProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        Validate(request);
        await EnsureBaseUrlAllowedAsync(request.BaseUrl, cancellationToken).ConfigureAwait(false);
        var isPi = IsPi(request.ProviderKind);
        var apiKey = isPi || string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey;
        var now = timeProvider.GetUtcNow();
        var record = new LlmProfileRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = request.Name.Trim(),
            ProviderKind = request.ProviderKind.Trim(),
            ModelId = NormalizedModelId(request),
            BaseUrl = string.IsNullOrWhiteSpace(request.BaseUrl) ? null : request.BaseUrl.Trim(),
            ProtectedApiKey = apiKey is null ? null : _protector.Protect(apiKey),
            KeySuffix = isPi
                ? "pi-oauth"
                : apiKey is null || apiKey.Length < 4
                    ? string.Empty
                    : apiKey[^4..],
            RequestsPerMinute = request.RequestsPerMinute,
            RequestsPerSecond = request.RequestsPerSecond,
            Priority = request.Priority,
            ThinkingMode = NormalizedThinkingMode(request),
            IsActiveDefault = false,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        dbContext.LlmProfiles.Add(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(record);
    }

    public async Task<LlmProfileView?> UpdateProfileAsync(
        string tenantId,
        Guid profileId,
        CreateLlmProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        Validate(request);
        var isPi = IsPi(request.ProviderKind);
        var record = await dbContext.LlmProfiles
            .FirstOrDefaultAsync(
                profile => profile.TenantId == tenantId && profile.Id == profileId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return null;
        }

        await EnsureBaseUrlAllowedAsync(request.BaseUrl, cancellationToken).ConfigureAwait(false);
        var baseUrl = string.IsNullOrWhiteSpace(request.BaseUrl) ? null : request.BaseUrl.Trim();
        var providerKind = request.ProviderKind.Trim();
        var endpointChanged =
            !string.Equals(record.BaseUrl, baseUrl, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(record.ProviderKind, providerKind, StringComparison.OrdinalIgnoreCase);

        record.Name = request.Name.Trim();
        record.ProviderKind = providerKind;
        record.ModelId = NormalizedModelId(request);
        record.BaseUrl = baseUrl;
        if (isPi)
        {
            record.ProtectedApiKey = null;
            record.KeySuffix = "pi-oauth";
        }
        else if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            record.ProtectedApiKey = _protector.Protect(request.ApiKey);
            record.KeySuffix = request.ApiKey.Length < 4 ? string.Empty : request.ApiKey[^4..];
        }
        else if (endpointChanged
            || string.Equals(record.KeySuffix, "pi-oauth", StringComparison.Ordinal))
        {
            // A stored key must never follow a redirected endpoint: changing the base URL
            // or provider clears it unless a new key arrives in the same request.
            record.ProtectedApiKey = null;
            record.KeySuffix = string.Empty;
        }

        record.RequestsPerMinute = request.RequestsPerMinute;
        record.RequestsPerSecond = request.RequestsPerSecond;
        record.Priority = request.Priority;
        record.ThinkingMode = NormalizedThinkingMode(request);
        record.UpdatedAtUtc = timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(record);
    }

    public async Task<LlmProfileView?> ActivateProfileAsync(
        string tenantId,
        Guid profileId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.LlmProfiles
            .Where(profile => profile.TenantId == tenantId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var target = records.FirstOrDefault(profile => profile.Id == profileId);
        if (target is null)
        {
            return null;
        }

        foreach (var record in records)
        {
            record.IsActiveDefault = record.Id == profileId;
            record.UpdatedAtUtc = timeProvider.GetUtcNow();
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(target);
    }

    public async Task<bool> DeleteProfileAsync(
        string tenantId,
        Guid profileId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.LlmProfiles
            .FirstOrDefaultAsync(
                profile => profile.TenantId == tenantId && profile.Id == profileId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        dbContext.LlmProfiles.Remove(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<LlmRetryPolicyView> GetRetryPolicyAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var values = await dbContext.SystemSettings
            .AsNoTracking()
            .Where(setting => setting.TenantId == tenantId)
            .ToDictionaryAsync(setting => setting.Key, setting => setting.Value, cancellationToken)
            .ConfigureAwait(false);
        return new LlmRetryPolicyView(
            ReadInt(values, RetryMax, 2),
            ReadInt(values, RetryBase, 250),
            ReadInt(values, RetryMaxDelay, 5000),
            ReadInt(values, RetryCircuit, 60),
            ReadBool(values, PoolFailover, true));
    }

    public async Task<LlmRetryPolicyView> SetRetryPolicyAsync(
        string tenantId,
        LlmRetryPolicyView policy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.MaxRetries is < 0 or > 10
            || policy.BaseDelayMs is < 1 or > 60_000
            || policy.MaxDelayMs < policy.BaseDelayMs
            || policy.CircuitBreakSeconds is < 1 or > 3600)
        {
            throw new ArgumentException("Retry policy values are outside allowed ranges.", nameof(policy));
        }

        await UpsertAsync(tenantId, RetryMax, policy.MaxRetries.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, RetryBase, policy.BaseDelayMs.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, RetryMaxDelay, policy.MaxDelayMs.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, RetryCircuit, policy.CircuitBreakSeconds.ToString(CultureInfo.InvariantCulture), cancellationToken);
        await UpsertAsync(tenantId, PoolFailover, policy.PoolFailoverEnabled ? "true" : "false", cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return policy;
    }

    public async Task<EngagementLlmView?> GetEngagementLlmAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.EngagementLlmProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);
        return record is null
            ? null
            : new EngagementLlmView(
                engagementId,
                JsonSerializer.Deserialize<List<Guid>>(record.ProfileIdsJson) ?? [],
                record.RotateWorkers);
    }

    public async Task<EngagementLlmView> SetEngagementLlmAsync(
        string tenantId,
        Guid engagementId,
        EngagementLlmView view,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view.ProfileIds.Count > 20)
        {
            throw new ArgumentException("An engagement can bind at most 20 LLM profiles.", nameof(view));
        }

        var known = await dbContext.LlmProfiles
            .AsNoTracking()
            .Where(profile => profile.TenantId == tenantId)
            .Select(profile => profile.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (view.ProfileIds.Any(id => !known.Contains(id)))
        {
            throw new ArgumentException("One or more profiles are not available for this tenant.", nameof(view));
        }

        var record = await dbContext.EngagementLlmProfiles
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            record = new EngagementLlmProfileRecord
            {
                TenantId = tenantId,
                EngagementId = engagementId
            };
            dbContext.EngagementLlmProfiles.Add(record);
        }

        record.ProfileIdsJson = JsonSerializer.Serialize(view.ProfileIds);
        record.RotateWorkers = view.RotateWorkers;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new EngagementLlmView(engagementId, view.ProfileIds, view.RotateWorkers);
    }

    private async Task UpsertAsync(string tenantId, string key, string value, CancellationToken cancellationToken)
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

    private static async Task EnsureBaseUrlAllowedAsync(
        string? baseUrl,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return;
        }

        var trimmed = baseUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("LLM base URL must be an absolute https URL.", nameof(baseUrl));
        }

        var (allowed, detail) = await OutboundUrlGuard
            .CheckAsync(trimmed, cancellationToken)
            .ConfigureAwait(false);
        if (!allowed)
        {
            throw new ArgumentException($"LLM base URL is not allowed: {detail}", nameof(baseUrl));
        }
    }

    private static void Validate(CreateLlmProfileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProviderKind);
        if (!IsPi(request.ProviderKind))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(request.ModelId);
        }

        if (request.RequestsPerMinute < 0 || request.RequestsPerSecond < 0)
        {
            throw new ArgumentException("Rate limits cannot be negative.", nameof(request));
        }
    }

    private static readonly HashSet<string> PiThinkingModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "auto",
        "off",
        "minimal",
        "low",
        "medium",
        "high",
        "xhigh"
    };

    private static bool IsPi(string providerKind) =>
        providerKind.Trim().Equals("Pi", StringComparison.OrdinalIgnoreCase);

    private static string NormalizedModelId(CreateLlmProfileRequest request) =>
        IsPi(request.ProviderKind) && string.IsNullOrWhiteSpace(request.ModelId)
            ? "auto"
            : request.ModelId.Trim();

    private static string NormalizedThinkingMode(CreateLlmProfileRequest request)
    {
        var mode = string.IsNullOrWhiteSpace(request.ThinkingMode)
            ? string.Empty
            : request.ThinkingMode.Trim();
        if (!IsPi(request.ProviderKind))
        {
            return mode;
        }

        if (mode.Length == 0)
        {
            return "auto";
        }

        if (!PiThinkingModes.Contains(mode))
        {
            throw new ArgumentException(
                "Thinking mode must be one of auto, off, minimal, low, medium, high, xhigh for Pi profiles.",
                nameof(request));
        }

        return mode.ToLowerInvariant();
    }

    private static int ReadInt(Dictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var value)
        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static bool ReadBool(Dictionary<string, string> values, string key, bool fallback) =>
        values.TryGetValue(key, out var value) && bool.TryParse(value, out var parsed)
            ? parsed
            : fallback;

    private static LlmProfileView ToView(LlmProfileRecord record) => new(
        record.Id,
        record.Name,
        record.ProviderKind,
        record.ModelId,
        record.BaseUrl,
        record.KeySuffix,
        record.RequestsPerMinute,
        record.RequestsPerSecond,
        record.Priority,
        record.ThinkingMode,
        record.IsActiveDefault,
        record.CircuitTrippedUntilUtc > DateTimeOffset.UtcNow,
        record.CircuitTrippedUntilUtc,
        record.FailureCount);
}