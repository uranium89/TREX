using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

using Trex.Application.Archive;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Findings;
using Trex.Infrastructure.Engagements;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>
/// Engagement workspace list, metadata, categories, and operator concurrency setting.
/// Metadata is a sidecar so the immutable engagement lifecycle/audit model is unchanged.
/// </summary>
public sealed partial class EfEngagementWorkspaceService(
    TrexDbContext dbContext,
    EngagementService engagements,
    TemplateService templates,
    IClock clock) : IEngagementWorkspaceService
{
    private const string ConcurrencyKey = "operations.max_concurrent_workers";
    private const int DefaultConcurrency = 4;
    private const int MaxConcurrency = 100;

    public async Task<EngagementWorkspacePage> ListAsync(
        string tenantId,
        EngagementListQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize is 20 or 50 or 100 ? query.PageSize : 20;
        var search = query.Q?.Trim() ?? string.Empty;

        var allEngagements = await dbContext.Engagements
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderByDescending(item => item.UpdatedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var metadata = await dbContext.EngagementMetadata
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .ToDictionaryAsync(item => item.EngagementId, cancellationToken)
            .ConfigureAwait(false);

        var categories = await dbContext.EngagementCategories
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .ToDictionaryAsync(item => item.Id, cancellationToken)
            .ConfigureAwait(false);

        var archivedIds = await dbContext.EngagementArchives
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId
                && (item.Status == ArchiveStatus.Verified
                    || item.Status == ArchiveStatus.Restored))
            .Select(item => item.EngagementId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var archivedSet = archivedIds.ToHashSet();

        var findingRows = await dbContext.Findings
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.Status != FindingStatus.Rejected)
            .Select(item => new { item.EngagementId, item.CvssScore })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var filtered = allEngagements.Where(engagement =>
        {
            if (query.Archived != archivedSet.Contains(engagement.Id))
            {
                return false;
            }

            if (query.Status is { } status && engagement.State != status)
            {
                return false;
            }

            metadata.TryGetValue(engagement.Id, out var meta);
            if (query.CategoryId is { } categoryId && meta?.CategoryId != categoryId)
            {
                return false;
            }

            if (search.Length == 0)
            {
                return true;
            }

            return engagement.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || engagement.Id.ToString("D").Contains(search, StringComparison.OrdinalIgnoreCase)
                || (meta?.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (meta?.Goal?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);
        }).ToList();

        var total = filtered.Count;
        var rows = filtered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(engagement => Map(
                engagement,
                metadata.GetValueOrDefault(engagement.Id),
                metadata.GetValueOrDefault(engagement.Id) is { CategoryId: { } categoryId }
                    ? categories.GetValueOrDefault(categoryId)
                    : null,
                archivedSet.Contains(engagement.Id),
                findingRows.Where(item => item.EngagementId == engagement.Id)
                    .Select(item => item.CvssScore)
                    .ToArray()))
            .ToArray();

        return new EngagementWorkspacePage(rows, page, pageSize, total);
    }

    public async Task<EngagementWorkspaceRow> CreateAsync(
        string tenantId,
        string actorId,
        CreateWorkspaceEngagementRequest request,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var actor = new ActorContext(actorId, AuditActorCategory.Human);
        var engagement = request.TemplateId is null
            ? await engagements.CreateAsync(
                tenantId, request.Name, actor, correlationId, cancellationToken)
                .ConfigureAwait(false)
            : await templates.StartEngagementAsync(
                tenantId,
                request.TemplateId.Value,
                request.Name,
                actor,
                correlationId,
                cancellationToken)
                .ConfigureAwait(false);

        var metadata = new EngagementMetadataRecord
        {
            TenantId = tenantId,
            EngagementId = engagement.Id,
            Description = Normalize(request.Description, 500, nameof(request.Description)),
            Goal = Normalize(request.Goal, 1000, nameof(request.Goal)),
            CategoryId = request.CategoryId,
            IsStarred = false,
            UpdatedAtUtc = clock.UtcNow
        };
        dbContext.EngagementMetadata.Add(metadata);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var category = metadata.CategoryId is { } categoryId
            ? await dbContext.EngagementCategories.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.TenantId == tenantId && item.Id == categoryId,
                    cancellationToken)
                .ConfigureAwait(false)
            : null;

        return Map(
            await dbContext.Engagements.AsNoTracking()
                .FirstAsync(item => item.TenantId == tenantId && item.Id == engagement.Id, cancellationToken)
                .ConfigureAwait(false),
            metadata,
            category,
            isArchived: false,
            []);
    }

    public async Task<EngagementWorkspaceRow?> UpdateMetadataAsync(
        string tenantId,
        string actorId,
        Guid engagementId,
        UpdateEngagementMetadataRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var engagement = await dbContext.Engagements
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == engagementId,
                cancellationToken)
            .ConfigureAwait(false);
        if (engagement is null)
        {
            return null;
        }

        var metadata = await dbContext.EngagementMetadata
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);
        if (metadata is null)
        {
            metadata = new EngagementMetadataRecord
            {
                TenantId = tenantId,
                EngagementId = engagementId,
                UpdatedAtUtc = clock.UtcNow
            };
            dbContext.EngagementMetadata.Add(metadata);
        }

        metadata.Description = Normalize(request.Description, 500, nameof(request.Description));
        metadata.Goal = Normalize(request.Goal, 1000, nameof(request.Goal));
        metadata.CategoryId = request.CategoryId;
        metadata.UpdatedAtUtc = clock.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var category = metadata.CategoryId is { } categoryId
            ? await dbContext.EngagementCategories.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.TenantId == tenantId && item.Id == categoryId,
                    cancellationToken)
                .ConfigureAwait(false)
            : null;

        return Map(engagement, metadata, category, isArchived: false, []);
    }

    public async Task<EngagementWorkspaceRow?> ToggleStarAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var engagement = await dbContext.Engagements
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == engagementId,
                cancellationToken)
            .ConfigureAwait(false);
        if (engagement is null)
        {
            return null;
        }

        var metadata = await dbContext.EngagementMetadata
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);
        if (metadata is null)
        {
            metadata = new EngagementMetadataRecord
            {
                TenantId = tenantId,
                EngagementId = engagementId,
                UpdatedAtUtc = clock.UtcNow
            };
            dbContext.EngagementMetadata.Add(metadata);
        }

        metadata.IsStarred = !metadata.IsStarred;
        metadata.UpdatedAtUtc = clock.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Map(engagement, metadata, null, isArchived: false, []);
    }

    public async Task<IReadOnlyList<EngagementCategoryView>> ListCategoriesAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        await dbContext.EngagementCategories
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderBy(item => item.Name)
            .Select(item => new EngagementCategoryView(item.Id, item.Name, item.ColorHex))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<EngagementCategoryView> CreateCategoryAsync(
        string tenantId,
        CreateCategoryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = NormalizeName(request.Name);
        var color = NormalizeColor(request.ColorHex);

        var category = new EngagementCategoryRecord
        {
            TenantId = tenantId,
            Id = Guid.NewGuid(),
            Name = name,
            ColorHex = color,
            CreatedAtUtc = clock.UtcNow
        };
        dbContext.EngagementCategories.Add(category);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception)
        {
            throw new ArgumentException(
                $"A category named '{name}' already exists for this tenant.", nameof(request), exception);
        }

        return new EngagementCategoryView(category.Id, category.Name, category.ColorHex);
    }

    public async Task<EngagementCategoryView?> UpdateCategoryAsync(
        string tenantId,
        Guid categoryId,
        CreateCategoryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var category = await dbContext.EngagementCategories
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == categoryId,
                cancellationToken)
            .ConfigureAwait(false);
        if (category is null)
        {
            return null;
        }

        category.Name = NormalizeName(request.Name);
        category.ColorHex = NormalizeColor(request.ColorHex);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception)
        {
            throw new ArgumentException(
                "Another category already uses that name.", nameof(request), exception);
        }

        return new EngagementCategoryView(category.Id, category.Name, category.ColorHex);
    }

    public async Task<bool> DeleteCategoryAsync(
        string tenantId,
        Guid categoryId,
        CancellationToken cancellationToken = default)
    {
        var category = await dbContext.EngagementCategories
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == categoryId,
                cancellationToken)
            .ConfigureAwait(false);
        if (category is null)
        {
            return false;
        }

        var assigned = await dbContext.EngagementMetadata
            .Where(item => item.TenantId == tenantId && item.CategoryId == categoryId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var metadata in assigned)
        {
            metadata.CategoryId = null;
            metadata.UpdatedAtUtc = clock.UtcNow;
        }

        dbContext.EngagementCategories.Remove(category);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<ConcurrencySettingsView> GetConcurrencyAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        var setting = await dbContext.SystemSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Key == ConcurrencyKey,
                cancellationToken)
            .ConfigureAwait(false);
        return new ConcurrencySettingsView(
            int.TryParse(setting?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? Math.Clamp(value, 1, MaxConcurrency)
                : DefaultConcurrency);
    }

    public async Task<ConcurrencySettingsView> SetConcurrencyAsync(
        string tenantId,
        int maxConcurrentWorkers,
        CancellationToken cancellationToken = default)
    {
        if (maxConcurrentWorkers is < 1 or > MaxConcurrency)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxConcurrentWorkers),
                $"Concurrency must be between 1 and {MaxConcurrency}.");
        }

        var setting = await dbContext.SystemSettings
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Key == ConcurrencyKey,
                cancellationToken)
            .ConfigureAwait(false);
        if (setting is null)
        {
            setting = new SystemSetting(
                tenantId, ConcurrencyKey, maxConcurrentWorkers.ToString(CultureInfo.InvariantCulture), clock.UtcNow);
            dbContext.SystemSettings.Add(setting);
        }
        else
        {
            setting.Update(
                maxConcurrentWorkers.ToString(CultureInfo.InvariantCulture), clock.UtcNow);
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new ConcurrencySettingsView(maxConcurrentWorkers);
    }

    public async Task<IReadOnlyList<EngagementArchiveSummary>> ListArchivesAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        await dbContext.EngagementArchives
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId)
            .OrderByDescending(item => item.CreatedAtUtc)
            .Select(item => new EngagementArchiveSummary(
                item.Id,
                item.EngagementId,
                item.Status.ToString(),
                item.CreatedAtUtc,
                item.RestoredAtUtc,
                item.RestoredEngagementId,
                item.FailureReason))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<EngagementWorkspaceRow> AttachTargetUrlAsync(
        string tenantId,
        Guid engagementId,
        string targetUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        var normalized = Normalize(targetUrl, 2048, nameof(targetUrl))
            ?? throw new ArgumentException("A target URL is required.", nameof(targetUrl));

        var engagement = await dbContext.Engagements
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.Id == engagementId,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(tenantId, engagementId);

        var metadata = await dbContext.EngagementMetadata
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId && item.EngagementId == engagementId,
                cancellationToken)
            .ConfigureAwait(false);
        if (metadata is null)
        {
            metadata = new EngagementMetadataRecord
            {
                TenantId = tenantId,
                EngagementId = engagementId,
                UpdatedAtUtc = clock.UtcNow
            };
            dbContext.EngagementMetadata.Add(metadata);
        }

        metadata.TargetUrl = normalized;
        metadata.UpdatedAtUtc = clock.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var category = metadata.CategoryId is { } categoryId
            ? await dbContext.EngagementCategories.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.TenantId == tenantId && item.Id == categoryId,
                    cancellationToken)
                .ConfigureAwait(false)
            : null;

        return Map(engagement, metadata, category, isArchived: false, []);
    }

    public async Task<string?> GetTargetUrlAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        await dbContext.EngagementMetadata
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .Select(item => item.TargetUrl)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

    private static EngagementWorkspaceRow Map(
        EngagementRecord engagement,
        EngagementMetadataRecord? metadata,
        EngagementCategoryRecord? category,
        bool isArchived,
        IReadOnlyList<decimal> scores)
    {
        var goal = metadata?.Goal;
        var totalGoals = string.IsNullOrWhiteSpace(goal) ? 0 : 1;
        var completedGoals = totalGoals == 1 && engagement.State == EngagementState.Completed ? 1 : 0;
        return new EngagementWorkspaceRow(
            engagement.Id,
            engagement.Name,
            engagement.State,
            engagement.CreatedAtUtc,
            engagement.UpdatedAtUtc,
            metadata?.Description,
            goal,
            metadata?.CategoryId,
            category?.Name,
            category?.ColorHex,
            metadata?.IsStarred ?? false,
            completedGoals,
            totalGoals,
            scores.Count(score => score >= 9.0m),
            scores.Count(score => score is >= 7.0m and < 9.0m),
            scores.Count(score => score is >= 4.0m and < 7.0m),
            scores.Count(score => score > 0m && score < 4.0m),
            isArchived,
            metadata?.TargetUrl);
    }

    private static string? Normalize(string? value, int maxLength, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"Value cannot exceed {maxLength} characters.", parameterName);
        }

        return trimmed;
    }

    private static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        if (trimmed.Length > 80)
        {
            throw new ArgumentException("Category names cannot exceed 80 characters.", nameof(name));
        }

        return trimmed;
    }

    private static string NormalizeColor(string color)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(color);
        var trimmed = color.Trim();
        if (!ColorPattern().IsMatch(trimmed))
        {
            throw new ArgumentException("Color must be a #RRGGBB hex value.", nameof(color));
        }

        return trimmed.ToUpperInvariant();
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorPattern();
}