using System.Text.Json;

using Microsoft.EntityFrameworkCore;

using Trex.Application.Registry;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Registry;

public sealed class EfSystemRegistryStore(TrexDbContext dbContext, TimeProvider timeProvider)
    : ISystemRegistryStore
{
    private static readonly (string Key, string Name, string Description)[] BuiltIns =
    [
        ("mainagent", "Main Agent", "Coordinates the engagement and explains posture."),
        ("planner", "Planner", "Turns goals into ordered intents."),
        ("worker", "Worker", "Executes a single approved intent."),
        ("goals", "Goals", "Maintains goal coverage and evidence-bound status."),
        ("retester", "Retester", "Runs authorized finding retests.")
    ];

    public async Task<IReadOnlyList<AgentDefinitionView>> ListAgentsAsync(
        string tenantId,
        CancellationToken cancellationToken = default)
    {
        await EnsureBuiltInsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var records = await dbContext.AgentDefinitions
            .AsNoTracking()
            .Where(agent => agent.TenantId == tenantId)
            .OrderByDescending(agent => agent.IsBuiltIn)
            .ThenBy(agent => agent.DisplayName)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(ToView).ToArray();
    }

    public async Task<AgentDefinitionView?> FindAgentAsync(
        string tenantId,
        Guid agentId,
        CancellationToken cancellationToken = default)
    {
        await EnsureBuiltInsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var record = await dbContext.AgentDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                agent => agent.TenantId == tenantId && agent.Id == agentId,
                cancellationToken)
            .ConfigureAwait(false);
        return record is null ? null : ToView(record);
    }

    public async Task<AgentDefinitionView> AddAgentAsync(
        string tenantId,
        CreateAgentDefinitionRequest request,
        bool builtIn,
        CancellationToken cancellationToken = default)
    {
        ValidateAgent(request);
        var now = timeProvider.GetUtcNow();
        var record = new AgentDefinitionRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Key = request.Key.Trim().ToLowerInvariant(),
            DisplayName = request.DisplayName.Trim(),
            Description = request.Description.Trim(),
            IsBuiltIn = builtIn,
            SystemPrompt = request.SystemPrompt.Trim(),
            ModelProfileId = string.IsNullOrWhiteSpace(request.ModelProfileId)
                ? null
                : request.ModelProfileId.Trim(),
            BoundMcpIdsJson = JsonSerializer.Serialize(request.BoundMcpIds ?? []),
            BoundSkillIdsJson = JsonSerializer.Serialize(request.BoundSkillIds ?? []),
            BoundToolIdsJson = JsonSerializer.Serialize(request.BoundToolIds ?? []),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        dbContext.AgentDefinitions.Add(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(record);
    }

    public async Task<AgentDefinitionView?> UpdateAgentAsync(
        string tenantId,
        Guid agentId,
        CreateAgentDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateAgent(request);
        var record = await dbContext.AgentDefinitions
            .FirstOrDefaultAsync(
                agent => agent.TenantId == tenantId && agent.Id == agentId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return null;
        }

        if (!record.IsBuiltIn
            && !string.Equals(record.Key, request.Key.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            record.Key = request.Key.Trim().ToLowerInvariant();
        }

        record.DisplayName = request.DisplayName.Trim();
        record.Description = request.Description.Trim();
        record.SystemPrompt = request.SystemPrompt.Trim();
        record.ModelProfileId = string.IsNullOrWhiteSpace(request.ModelProfileId)
            ? null
            : request.ModelProfileId.Trim();
        record.BoundMcpIdsJson = JsonSerializer.Serialize(request.BoundMcpIds ?? []);
        record.BoundSkillIdsJson = JsonSerializer.Serialize(request.BoundSkillIds ?? []);
        record.BoundToolIdsJson = JsonSerializer.Serialize(request.BoundToolIds ?? []);
        record.UpdatedAtUtc = timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(record);
    }

    public async Task<bool> DeleteAgentAsync(
        string tenantId,
        Guid agentId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.AgentDefinitions
            .FirstOrDefaultAsync(
                agent => agent.TenantId == tenantId && agent.Id == agentId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null || record.IsBuiltIn)
        {
            return false;
        }

        dbContext.AgentDefinitions.Remove(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<IReadOnlyList<SkillDefinitionView>> ListSkillsAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        await dbContext.SkillDefinitions
            .AsNoTracking()
            .Where(skill => skill.TenantId == tenantId)
            .OrderBy(skill => skill.Name)
            .Select(skill => new SkillDefinitionView(
                skill.Id,
                skill.Name,
                skill.Description,
                skill.ContentMarkdown,
                skill.Enabled,
                skill.UpdatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    public async Task<SkillDefinitionView> AddSkillAsync(
        string tenantId,
        CreateSkillDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateSkill(request);
        var record = new SkillDefinitionRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = request.Name.Trim(),
            Description = request.Description.Trim(),
            ContentMarkdown = request.ContentMarkdown.Trim(),
            Enabled = request.Enabled,
            UpdatedAtUtc = timeProvider.GetUtcNow()
        };
        dbContext.SkillDefinitions.Add(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new SkillDefinitionView(
            record.Id, record.Name, record.Description, record.ContentMarkdown,
            record.Enabled, record.UpdatedAtUtc);
    }

    public async Task<SkillDefinitionView?> UpdateSkillAsync(
        string tenantId,
        Guid skillId,
        CreateSkillDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateSkill(request);
        var record = await dbContext.SkillDefinitions
            .FirstOrDefaultAsync(
                skill => skill.TenantId == tenantId && skill.Id == skillId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return null;
        }

        record.Name = request.Name.Trim();
        record.Description = request.Description.Trim();
        record.ContentMarkdown = request.ContentMarkdown.Trim();
        record.Enabled = request.Enabled;
        record.UpdatedAtUtc = timeProvider.GetUtcNow();
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new SkillDefinitionView(
            record.Id, record.Name, record.Description, record.ContentMarkdown,
            record.Enabled, record.UpdatedAtUtc);
    }

    public async Task<bool> DeleteSkillAsync(
        string tenantId,
        Guid skillId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.SkillDefinitions
            .FirstOrDefaultAsync(
                skill => skill.TenantId == tenantId && skill.Id == skillId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        dbContext.SkillDefinitions.Remove(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> DeleteMcpServerAsync(
        string tenantId,
        Guid serverId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.McpServers
            .FirstOrDefaultAsync(
                server => server.TenantId == tenantId && server.Id == serverId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        dbContext.McpServers.Remove(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<bool> DeleteCustomToolAsync(
        string tenantId,
        Guid toolId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.ToolDefinitions
            .FirstOrDefaultAsync(
                tool => tool.TenantId == tenantId && tool.Id == toolId,
                cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        dbContext.ToolDefinitions.Remove(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task EnsureBuiltInsAsync(string tenantId, CancellationToken cancellationToken)
    {
        var existing = await dbContext.AgentDefinitions
            .Where(agent => agent.TenantId == tenantId && agent.IsBuiltIn)
            .Select(agent => agent.Key)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var missing = BuiltIns.Where(item => !existing.Contains(item.Key)).ToArray();
        if (missing.Length == 0)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        foreach (var (key, name, description) in missing)
        {
            dbContext.AgentDefinitions.Add(new AgentDefinitionRecord
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Key = key,
                DisplayName = name,
                Description = description,
                IsBuiltIn = true,
                SystemPrompt =
                    $"You are the TREX {name}. Follow the approved Rules of Engagement, scope, "
                    + "and action policy. Never bypass human approval or claim unverified coverage.",
                BoundMcpIdsJson = "[]",
                BoundSkillIdsJson = "[]",
                BoundToolIdsJson = "[]",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateAgent(CreateAgentDefinitionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Key);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DisplayName);
        if (request.Key.Trim().Length > 80 || request.DisplayName.Trim().Length > 200)
        {
            throw new ArgumentException("Agent key or display name is too long.", nameof(request));
        }
    }

    private static void ValidateSkill(CreateSkillDefinitionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        if (request.Name.Trim().Length > 200 || request.ContentMarkdown.Length > 20_000)
        {
            throw new ArgumentException("Skill name or content exceeds limits.", nameof(request));
        }
    }

    private static AgentDefinitionView ToView(AgentDefinitionRecord record) => new(
        record.Id,
        record.Key,
        record.DisplayName,
        record.Description,
        record.IsBuiltIn,
        record.SystemPrompt,
        record.ModelProfileId,
        JsonSerializer.Deserialize<List<Guid>>(record.BoundMcpIdsJson) ?? [],
        JsonSerializer.Deserialize<List<Guid>>(record.BoundSkillIdsJson) ?? [],
        JsonSerializer.Deserialize<List<Guid>>(record.BoundToolIdsJson) ?? [],
        record.UpdatedAtUtc);
}