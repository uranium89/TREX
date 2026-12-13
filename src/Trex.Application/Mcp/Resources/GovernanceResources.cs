using System.Text.Json;

using Trex.Application.Engagements;
using Trex.Application.Findings;
using Trex.Application.Identity;

namespace Trex.Application.Mcp.Resources;

/// <summary>
/// Read-only MCP resources over governance data, exposed with a <c>trex://</c> URI scheme and
/// gated on <see cref="Capability.ReadEvidence"/>. Resource content never includes RoE hashes,
/// credentials, or raw evidence.
/// </summary>
public sealed class GovernanceResources(EngagementService engagements, IFindingCatalog findings) : IMcpResourceSet
{
    public async Task<IReadOnlyList<McpResourceDescriptor>> ListAsync(
        McpRequestContext context,
        CancellationToken cancellationToken = default)
    {
        if (!context.Capabilities.Contains(Capability.ReadEvidence))
        {
            return [];
        }

        var descriptors = new List<McpResourceDescriptor>();
        var engagementList = await engagements
            .ListAsync(context.TenantId, cancellationToken)
            .ConfigureAwait(false);
        foreach (var engagement in engagementList)
        {
            descriptors.Add(new McpResourceDescriptor(
                $"trex://engagements/{engagement.Id:D}",
                engagement.Name,
                "Engagement summary",
                "application/json"));
        }

        var findingsPage = await findings
            .SearchAsync(context.TenantId, new FindingSearchQuery(PageSize: 100), cancellationToken)
            .ConfigureAwait(false);
        foreach (var finding in findingsPage.Items)
        {
            descriptors.Add(new McpResourceDescriptor(
                $"trex://findings/{finding.Id:D}",
                finding.Title,
                "Finding summary",
                "application/json"));
        }

        return descriptors;
    }

    public async Task<ReadResourceResult> ReadAsync(
        McpRequestContext context,
        string uri,
        CancellationToken cancellationToken = default)
    {
        if (!context.Capabilities.Contains(Capability.ReadEvidence))
        {
            throw new McpResourceNotFoundException(uri);
        }

        var content = await ReadCoreAsync(context, uri, cancellationToken).ConfigureAwait(false);
        if (content is null)
        {
            throw new McpResourceNotFoundException(uri);
        }

        return new ReadResourceResult([content]);
    }

    private async Task<McpResourceContent?> ReadCoreAsync(
        McpRequestContext context,
        string uri,
        CancellationToken cancellationToken)
    {
        if (uri.StartsWith("trex://engagements/", StringComparison.Ordinal)
            && ParseId(uri, "trex://engagements/") is { } engagementId)
        {
            var engagement = await engagements
                .FindAsync(context.TenantId, engagementId, cancellationToken)
                .ConfigureAwait(false);
            if (engagement is null)
            {
                return null;
            }

            return Text(uri, new
            {
                id = engagement.Id,
                name = engagement.Name,
                state = engagement.State.ToString(),
                createdAtUtc = engagement.CreatedAtUtc,
                updatedAtUtc = engagement.UpdatedAtUtc
            });
        }

        if (uri.StartsWith("trex://findings/", StringComparison.Ordinal)
            && ParseId(uri, "trex://findings/") is { } findingId)
        {
            var finding = await findings
                .FindListItemAsync(context.TenantId, findingId, cancellationToken)
                .ConfigureAwait(false);
            return finding is null ? null : Text(uri, finding);
        }

        return null;
    }

    private static McpResourceContent Text(string uri, object value) =>
        new(uri, "application/json", JsonSerializer.Serialize(value, McpJson.Options));

    private static Guid? ParseId(string uri, string prefix)
    {
        var raw = uri[prefix.Length..];
        var separator = raw.IndexOf('/');
        if (separator >= 0)
        {
            raw = raw[..separator];
        }

        return Guid.TryParse(raw, out var id) ? id : null;
    }
}