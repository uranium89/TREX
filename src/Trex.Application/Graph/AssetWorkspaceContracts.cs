using Trex.Domain.Graph;

namespace Trex.Application.Graph;

public sealed record GlobalAssetItem(
    Guid Id,
    Guid EngagementId,
    string EngagementName,
    AssetType Type,
    string Value,
    string Source,
    string? Provenance,
    Guid? ParentAssetId,
    int EdgeCount,
    DateTimeOffset DiscoveredAtUtc);

public sealed record AssetSearchQuery(
    string? Dsl = null,
    int Page = 1,
    int PageSize = 50);

public sealed record AssetSearchPage(
    IReadOnlyList<GlobalAssetItem> Items,
    int Total,
    int Page,
    int PageSize,
    string? ParsedFilter);

public sealed record AssetDslFilter(
    string? Type,
    string? Value,
    string? Engagement,
    string? Source,
    string? FreeText)
{
    public static AssetDslFilter Parse(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new AssetDslFilter(null, null, null, null, null);
        }

        string? type = null;
        string? value = null;
        string? engagement = null;
        string? source = null;
        var free = new List<string>();
        foreach (var token in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = token.IndexOf(':');
            if (separator <= 0 || separator == token.Length - 1)
            {
                free.Add(token);
                continue;
            }

            var key = token[..separator].ToLowerInvariant();
            var item = token[(separator + 1)..];
            switch (key)
            {
                case "type":
                    type = item;
                    break;
                case "value":
                case "host":
                    value = item;
                    break;
                case "engagement":
                    engagement = item;
                    break;
                case "source":
                    source = item;
                    break;
                default:
                    free.Add(token);
                    break;
            }
        }

        return new AssetDslFilter(
            type,
            value,
            engagement,
            source,
            free.Count == 0 ? null : string.Join(' ', free));
    }
}

public interface IGlobalAssetCatalog
{
    Task<AssetSearchPage> SearchAsync(
        string tenantId,
        AssetSearchQuery query,
        CancellationToken cancellationToken = default);
}