using Microsoft.EntityFrameworkCore;

using Trex.Application.Tools;
using Trex.Domain.Tools;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Tools;

public sealed class EfToolRegistryRepository(TrexDbContext dbContext) : IToolRegistryRepository
{
    public async Task<McpServerDefinition?> FindServerAsync(
        string tenantId, Guid serverId, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.McpServers
            .AsNoTracking()
            .FirstOrDefaultAsync(
                server => server.TenantId == tenantId && server.Id == serverId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<McpServerDefinition?> FindLatestServerAsync(
        string tenantId, string name, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.McpServers
            .AsNoTracking()
            .Where(server => server.TenantId == tenantId && server.Name == name)
            .OrderByDescending(server => server.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<McpServerDefinition>> ListServersAsync(
        string tenantId, CancellationToken cancellationToken = default)
    {
        var records = await dbContext.McpServers
            .AsNoTracking()
            .Where(server => server.TenantId == tenantId)
            .OrderBy(server => server.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default)
    {
        dbContext.McpServers.Add(McpServerRecord.FromDomain(server));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveServerAsync(McpServerDefinition server, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.McpServers
            .FirstAsync(item => item.TenantId == server.TenantId && item.Id == server.Id, cancellationToken)
            .ConfigureAwait(false);
        record.IsEnabled = server.IsEnabled;
        record.Revision = server.Revision;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ToolDefinition?> FindToolAsync(
        string tenantId, Guid toolId, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ToolDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                tool => tool.TenantId == tenantId && tool.Id == toolId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<ToolDefinition?> FindLatestToolAsync(
        string tenantId, string name, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ToolDefinitions
            .AsNoTracking()
            .Where(tool => tool.TenantId == tenantId && tool.Name == name)
            .OrderByDescending(tool => tool.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<ToolDefinition>> ListToolsAsync(
        string tenantId, CancellationToken cancellationToken = default)
    {
        var records = await dbContext.ToolDefinitions
            .AsNoTracking()
            .Where(tool => tool.TenantId == tenantId)
            .OrderBy(tool => tool.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task AddToolAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
    {
        dbContext.ToolDefinitions.Add(ToolDefinitionRecord.FromDomain(tool));
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveToolAsync(
        ToolDefinition tool, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ToolDefinitions
            .FirstAsync(
                item => item.TenantId == tool.TenantId && item.Id == tool.Id,
                cancellationToken)
            .ConfigureAwait(false);
        record.IsEnabled = tool.IsEnabled;
        record.Revision = tool.Revision;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EngagementToolAllowlist?> FindAllowlistAsync(
        string tenantId,
        Guid engagementId,
        Guid toolId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ToolAllowlists
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.TenantId == tenantId
                    && item.EngagementId == engagementId
                    && item.ToolId == toolId,
                cancellationToken)
            .ConfigureAwait(false);
        return record?.ToDomain();
    }

    public async Task<IReadOnlyList<EngagementToolAllowlist>> ListAllowlistAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.ToolAllowlists
            .AsNoTracking()
            .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(record => record.ToDomain()).ToArray();
    }

    public async Task UpsertAllowlistAsync(
        EngagementToolAllowlist allowlist,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ToolAllowlists
            .FirstOrDefaultAsync(
                item => item.TenantId == allowlist.TenantId
                    && item.EngagementId == allowlist.EngagementId
                    && item.ToolId == allowlist.ToolId,
                cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            dbContext.ToolAllowlists.Add(ToolAllowlistRecord.FromDomain(allowlist));
        }
        else
        {
            record.ToolVersion = allowlist.ToolVersion;
            record.IsEnabled = allowlist.IsEnabled;
            record.Revision = allowlist.Revision;
            record.ApprovedBy = allowlist.ApprovedBy;
            record.ApprovedAtUtc = allowlist.ApprovedAtUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}