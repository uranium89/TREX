using System.Text.Json;

using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Infrastructure.Governance;

/// <summary>
/// Explicit JSON shape for RoE scope/action/rate lists. Keeping DTOs separate prevents
/// persistence format details from leaking into the domain model.
/// </summary>
internal static class RoeSerialization
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string SerializeRules(IReadOnlyList<ScopeRule> rules) =>
        JsonSerializer.Serialize(
            rules.Select(rule => new ScopeRuleDto(
                rule.ListKind.ToString(),
                rule.TargetType.ToString(),
                rule.Pattern,
                rule.Ports?.From,
                rule.Ports?.To)).ToArray(),
            Options);

    public static IReadOnlyList<ScopeRule> DeserializeRules(string json, ScopeListKind listKind)
    {
        var dtos = JsonSerializer.Deserialize<ScopeRuleDto[]>(json, Options) ?? [];
        return dtos.Select(dto => ScopeRule.Rehydrate(
            listKind,
            Enum.Parse<ScopeTargetType>(dto.TargetType, ignoreCase: false),
            dto.Pattern,
            dto.PortFrom is null || dto.PortTo is null
                ? null
                : PortRange.Create(dto.PortFrom.Value, dto.PortTo.Value))).ToArray();
    }

    public static string SerializeActions(IReadOnlyList<ActionClass> actions) =>
        JsonSerializer.Serialize(actions.Select(action => action.ToString()).ToArray(), Options);

    public static IReadOnlyList<ActionClass> DeserializeActions(string json)
    {
        var values = JsonSerializer.Deserialize<string[]>(json, Options) ?? [];
        return values.Select(value => Enum.Parse<ActionClass>(value, ignoreCase: false)).ToArray();
    }

    public static string SerializeRateLimits(IReadOnlyList<RateLimit> rateLimits) =>
        JsonSerializer.Serialize(
            rateLimits.Select(limit => new RateLimitDto(
                limit.Name,
                limit.MaxActions,
                limit.Window.TotalSeconds)).ToArray(),
            Options);

    public static IReadOnlyList<RateLimit> DeserializeRateLimits(string json)
    {
        var dtos = JsonSerializer.Deserialize<RateLimitDto[]>(json, Options) ?? [];
        return dtos.Select(dto => RateLimit.Rehydrate(
            dto.Name,
            dto.MaxActions,
            TimeSpan.FromSeconds(dto.WindowSeconds))).ToArray();
    }

    private sealed record ScopeRuleDto(
        string ListKind,
        string TargetType,
        string Pattern,
        int? PortFrom,
        int? PortTo);

    private sealed record RateLimitDto(string Name, int MaxActions, double WindowSeconds);
}