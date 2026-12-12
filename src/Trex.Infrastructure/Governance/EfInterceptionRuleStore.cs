using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

public sealed class EfInterceptionRuleStore(TrexDbContext dbContext) : IInterceptionRuleStore
{
    public async Task<IReadOnlyList<InterceptionRuleView>> ListRulesAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        await dbContext.InterceptionRules
            .AsNoTracking()
            .Where(rule => rule.TenantId == tenantId)
            .OrderByDescending(rule => rule.Priority)
            .Select(rule => ToView(rule))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<InterceptionRuleView> AddRuleAsync(
        string tenantId,
        CreateInterceptionRuleRequest request,
        CancellationToken cancellationToken = default)
    {
        Validate(request);
        var record = new InterceptionRuleRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EngagementId = request.EngagementId,
            Name = request.Name.Trim(),
            MatcherKind = request.MatcherKind.Trim(),
            Pattern = request.Pattern.Trim(),
            Action = request.Action.Trim(),
            Reason = request.Reason.Trim(),
            Priority = request.Priority,
            Enabled = request.Enabled
        };
        dbContext.InterceptionRules.Add(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(record);
    }

    public async Task<InterceptionRuleView?> UpdateRuleAsync(
        string tenantId,
        Guid ruleId,
        CreateInterceptionRuleRequest request,
        CancellationToken cancellationToken = default)
    {
        Validate(request);
        var record = await dbContext.InterceptionRules
            .FirstOrDefaultAsync(
                rule => rule.TenantId == tenantId && rule.Id == ruleId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return null;
        }

        record.EngagementId = request.EngagementId;
        record.Name = request.Name.Trim();
        record.MatcherKind = request.MatcherKind.Trim();
        record.Pattern = request.Pattern.Trim();
        record.Action = request.Action.Trim();
        record.Reason = request.Reason.Trim();
        record.Priority = request.Priority;
        record.Enabled = request.Enabled;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(record);
    }

    public async Task<bool> DeleteRuleAsync(
        string tenantId,
        Guid ruleId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.InterceptionRules
            .FirstOrDefaultAsync(
                rule => rule.TenantId == tenantId && rule.Id == ruleId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        dbContext.InterceptionRules.Remove(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<IReadOnlyList<AssetInterceptionRuleView>> ListAssetRulesAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        await dbContext.AssetInterceptionRules
            .AsNoTracking()
            .Where(rule => rule.TenantId == tenantId)
            .OrderBy(rule => rule.Pattern)
            .Select(rule => new AssetInterceptionRuleView(
                rule.Id, rule.Pattern, rule.PatternKind, rule.GateMode, rule.Notes))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<AssetInterceptionRuleView> AddAssetRuleAsync(
        string tenantId,
        CreateAssetInterceptionRuleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.TryParse<AssetPatternKind>(request.PatternKind, true, out _))
        {
            throw new ArgumentException("Unknown asset pattern kind.", nameof(request));
        }

        if (!Enum.TryParse<AssetGateMode>(request.GateMode, true, out _))
        {
            throw new ArgumentException("Unknown asset gate mode.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.Pattern);
        var record = new AssetInterceptionRuleRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Pattern = request.Pattern.Trim(),
            PatternKind = request.PatternKind.Trim(),
            GateMode = request.GateMode.Trim(),
            Notes = request.Notes.Trim(),
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        dbContext.AssetInterceptionRules.Add(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new AssetInterceptionRuleView(
            record.Id, record.Pattern, record.PatternKind, record.GateMode, record.Notes);
    }

    public async Task<bool> DeleteAssetRuleAsync(
        string tenantId,
        Guid ruleId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.AssetInterceptionRules
            .FirstOrDefaultAsync(
                rule => rule.TenantId == tenantId && rule.Id == ruleId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        dbContext.AssetInterceptionRules.Remove(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static void Validate(CreateInterceptionRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        if (!Enum.TryParse<InterceptionMatcherKind>(request.MatcherKind, true, out var matcher))
        {
            throw new ArgumentException("Unknown matcher kind.", nameof(request));
        }

        if (!Enum.TryParse<InterceptionAction>(request.Action, true, out _))
        {
            throw new ArgumentException("Unknown interception action.", nameof(request));
        }

        if (matcher == InterceptionMatcherKind.ArgvPrefix
            && !ArgvPrefixMatcher.TryValidate(request.Pattern, out _, out var reason))
        {
            throw new ArgumentException(reason, nameof(request));
        }

        if (matcher == InterceptionMatcherKind.Regex)
        {
            try
            {
                _ = new Regex(request.Pattern, RegexOptions.None, TimeSpan.FromMilliseconds(250));
            }
            catch (ArgumentException exception)
            {
                throw new ArgumentException("Regex pattern is invalid.", nameof(request), exception);
            }
        }
    }

    private static InterceptionRuleView ToView(InterceptionRuleRecord rule) => new(
        rule.Id,
        rule.EngagementId,
        rule.Name,
        rule.MatcherKind,
        rule.Pattern,
        rule.Action,
        rule.Reason,
        rule.Priority,
        rule.Enabled);
}

/// <summary>Kept in the Application layer in a real system; mirrored here for validation.</summary>
#pragma warning disable CA1720 // "String" is the documented matcher-kind name.
public enum InterceptionMatcherKind
{
    String,
    Regex,
    ArgvPrefix
}
#pragma warning restore CA1720

public enum InterceptionAction
{
    Allow,
    Ask,
    Deny
}

public enum AssetPatternKind
{
    Host,
    Cidr,
    DomainSuffix
}

public enum AssetGateMode
{
    RequireApproval,
    Deny,
    AllowInRoe
}