using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

using Trex.Application.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// Resolves database-backed LLM profiles for an engagement: engagement-bound profiles first
/// (in binding order), otherwise the tenant's active default ordered by priority. Tenant
/// isolation is enforced in every query and circuit-tripped profiles are skipped.
/// </summary>
public sealed class DbLlmProfileResolver(
    TrexDbContext dbContext,
    IDataProtectionProvider protectionProvider,
    TimeProvider timeProvider) : ILlmProfileResolver
{
    private readonly IDataProtector _protector =
        protectionProvider.CreateProtector("trex.llm.profile-keys.v1");

    public async Task<IReadOnlyList<ResolvedLlmProfile>> ResolveForEngagementAsync(
        string tenantId,
        Guid? engagementId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        var now = timeProvider.GetUtcNow();
        var records = new List<LlmProfileRecord>();

        if (engagementId is { } id)
        {
            var binding = await dbContext.EngagementLlmProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.TenantId == tenantId && item.EngagementId == id,
                    cancellationToken)
                .ConfigureAwait(false);
            var profileIds = binding is null
                ? []
                : JsonSerializer.Deserialize<List<Guid>>(binding.ProfileIdsJson) ?? [];
            if (profileIds.Count > 0)
            {
                var bound = await dbContext.LlmProfiles
                    .AsNoTracking()
                    .Where(profile => profile.TenantId == tenantId && profileIds.Contains(profile.Id))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var profileId in profileIds)
                {
                    var record = bound.FirstOrDefault(profile => profile.Id == profileId);
                    if (record is not null && !IsCircuited(record, now))
                    {
                        records.Add(record);
                    }
                }
            }
        }

        if (records.Count == 0)
        {
            records.AddRange(await dbContext.LlmProfiles
                .AsNoTracking()
                .Where(profile => profile.TenantId == tenantId && profile.IsActiveDefault)
                .OrderBy(profile => profile.Priority)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false));
            records.RemoveAll(record => IsCircuited(record, now));
        }

        return records.Select(ToResolved).ToArray();
    }

    private static bool IsCircuited(LlmProfileRecord record, DateTimeOffset now) =>
        record.CircuitTrippedUntilUtc is { } trippedUntil && trippedUntil > now;

    private ResolvedLlmProfile ToResolved(LlmProfileRecord record)
    {
        var isPi = record.ProviderKind.Equals("Pi", StringComparison.OrdinalIgnoreCase);
        string? apiKey = null;
        if (!isPi && !string.IsNullOrWhiteSpace(record.ProtectedApiKey))
        {
            try
            {
                apiKey = _protector.Unprotect(record.ProtectedApiKey);
            }
            catch (CryptographicException)
            {
                // A key that cannot be unprotected must not be used or surfaced.
                apiKey = null;
            }
        }

        var thinkingMode = isPi && string.IsNullOrWhiteSpace(record.ThinkingMode)
            ? "auto"
            : record.ThinkingMode;
        return new ResolvedLlmProfile(
            record.Id,
            record.Name,
            record.ProviderKind,
            isPi && string.IsNullOrWhiteSpace(record.ModelId) ? "auto" : record.ModelId,
            record.BaseUrl,
            apiKey,
            thinkingMode,
            record.RequestsPerMinute,
            record.RequestsPerSecond,
            isPi);
    }
}