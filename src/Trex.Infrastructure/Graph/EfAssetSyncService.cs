using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Graph;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Graph;
using Trex.Domain.Scope;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Graph;

public sealed class EfAssetSyncService(
    TrexDbContext dbContext,
    GraphService graph,
    RoeService roe,
    AuditService audit,
    TimeProvider timeProvider) : IAssetSyncService
{
    private const string SyncSource = "asset-sync";

    public async Task<AssetSyncPreviewResult> PreviewAsync(
        string tenantId,
        string payload,
        CancellationToken cancellationToken = default)
    {
        var items = Parse(payload);
        var existing = await ExistingKeysAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var result = new List<AssetSyncItem>();
        var duplicate = 0;
        foreach (var item in items)
        {
            var key = Key(item.Kind, item.Value);
            if (existing.Contains(key))
            {
                duplicate++;
                result.Add(item with { IsNew = false });
            }
            else
            {
                result.Add(item with { IsNew = true });
            }
        }

        return new AssetSyncPreviewResult(
            result.Count(item => item.IsNew),
            duplicate,
            result);
    }

    public async Task<AssetSyncPreviewResult> ImportAsync(
        string tenantId,
        ActorContext actor,
        IReadOnlyList<AssetSyncItem> items,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var existing = await ExistingKeysAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var imported = new List<AssetSyncItem>();
        var duplicates = 0;
        foreach (var item in items)
        {
            var key = Key(item.Kind, item.Value);
            if (!existing.Add(key))
            {
                duplicates++;
                continue;
            }

            var type = ParseType(item.Kind);
            await graph.AddAssetAsync(
                Asset.Create(
                    tenantId,
                    Guid.Empty,
                    type,
                    item.Value,
                    SyncSource,
                    item.ParentValue is null ? "imported" : $"parent={item.ParentValue}",
                    now),
                cancellationToken).ConfigureAwait(false);
            imported.Add(item with { IsNew = true });
        }

        await audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "assets.sync.imported",
                OccurredAtUtc = now,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = $"Imported {imported.Count} asset(s); {duplicates} duplicate(s) skipped. "
                    + "No scope or RoE authorization was granted."
            },
            cancellationToken).ConfigureAwait(false);
        return new AssetSyncPreviewResult(imported.Count, duplicates, imported);
    }

    public async Task<AssetSyncStageResult> StageDraftRoeAsync(
        string tenantId,
        ActorContext actor,
        AssetSyncStageRequest request,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.AuthorizingParty);

        var rules = new List<ScopeRule>();
        foreach (var item in request.Items)
        {
            if (ParseType(item.Kind) is not (AssetType.Host or AssetType.IpAddress))
            {
                continue;
            }

            string pattern = item.Value;
            if (Uri.TryCreate(item.Value, UriKind.Absolute, out var uri))
            {
                pattern = uri.Host;
            }

            try
            {
                rules.Add(ScopeRule.Create(ScopeListKind.Allow, pattern));
            }
            catch (ArgumentException)
            {
                // Skip values that are not valid host/CIDR scope patterns.
            }
        }

        if (rules.Count == 0)
        {
            throw new ArgumentException(
                "No selected assets can be expressed as host or CIDR scope rules.", nameof(request));
        }

        var now = timeProvider.GetUtcNow();
        var hash = Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes(string.Join('\n', rules.Select(rule => rule.Pattern)))));
        var content = new RoeContent
        {
            AuthorizingParty = request.AuthorizingParty.Trim(),
            DocumentHash = hash,
            SignatureMetadata = "asset-sync-staging",
            ValidFromUtc = now.AddMinutes(-5),
            ValidUntilUtc = now.AddDays(30),
            TimeZoneId = "UTC",
            AllowRules = rules,
            DenyRules = [],
            PermittedActionClasses = [ActionClass.Passive, ActionClass.ActiveRead],
            RateLimits = [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))]
        };
        var draft = await roe.CreateDraftAsync(
            tenantId,
            request.EngagementId,
            content,
            actor,
            correlationId,
            cancellationToken).ConfigureAwait(false);
        return new AssetSyncStageResult(
            request.EngagementId,
            draft.Version,
            rules.Count);
    }

    private async Task<HashSet<string>> ExistingKeysAsync(
        string tenantId,
        CancellationToken cancellationToken)
    {
        var assets = await dbContext.GraphAssets
            .AsNoTracking()
            .Where(asset => asset.TenantId == tenantId)
            .Select(asset => new { asset.Type, asset.Value })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return assets.Select(asset => Key(asset.Type.ToString(), asset.Value)).ToHashSet(StringComparer.Ordinal);
    }

    private static string Key(string kind, string value) =>
        $"{ParseType(kind)}:{value.Trim().ToLowerInvariant()}";

    private static AssetType ParseType(string kind) => kind.Trim().ToLowerInvariant() switch
    {
        "company" or "host" or "domain" or "subdomain" or "rootdomain" => AssetType.Host,
        "ip" or "ipaddress" => AssetType.IpAddress,
        "port" => AssetType.Port,
        "service" or "app" => AssetType.Service,
        "endpoint" or "url" => AssetType.Endpoint,
        _ => AssetType.Host
    };

    private static AssetSyncItem[] Parse(string payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        var trimmed = payload.Trim();
        var items = new List<AssetSyncItem>();
        if (trimmed.StartsWith('[') || trimmed.StartsWith('{'))
        {
            using var document = JsonDocument.Parse(trimmed);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                root = root.TryGetProperty("assets", out var assets) ? assets : root;
            }

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                {
                    if (element.ValueKind == JsonValueKind.String)
                    {
                        items.Add(new AssetSyncItem(InferKind(element.GetString()!), element.GetString()!));
                    }
                    else if (element.ValueKind == JsonValueKind.Object)
                    {
                        var value = element.TryGetProperty("value", out var valueElement)
                            ? valueElement.GetString()
                            : element.TryGetProperty("host", out var hostElement)
                                ? hostElement.GetString()
                                : null;
                        var kind = element.TryGetProperty("type", out var typeElement)
                            ? typeElement.GetString()
                            : null;
                        var parent = element.TryGetProperty("parent", out var parentElement)
                            ? parentElement.GetString()
                            : null;
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            items.Add(new AssetSyncItem(kind ?? InferKind(value), value.Trim(), true, parent));
                        }
                    }
                }
            }
        }
        else
        {
            foreach (var line in trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("type,", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("kind,", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var parts = line.Split(',', StringSplitOptions.TrimEntries);
                var kind = parts.Length >= 2 ? parts[0] : InferKind(parts[0]);
                var value = parts.Length >= 2 ? parts[1] : parts[0];
                if (!string.IsNullOrWhiteSpace(value))
                {
                    items.Add(new AssetSyncItem(kind, value));
                }
            }
        }

        return items
            .Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .DistinctBy(item => Key(item.Kind, item.Value), StringComparer.Ordinal)
            .ToArray();
    }

    private static string InferKind(string value) =>
        System.Net.IPAddress.TryParse(value, out _) ? "ip" : "host";
}