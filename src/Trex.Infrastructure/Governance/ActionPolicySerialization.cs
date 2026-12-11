using System.Text.Json;

using Trex.Domain.Governance;

namespace Trex.Infrastructure.Governance;

internal static class ActionPolicySerialization
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string SerializeModes(IReadOnlyDictionary<ActionClass, ApprovalMode> modes) =>
        JsonSerializer.Serialize(
            modes.ToDictionary(
                item => item.Key.ToString(),
                item => item.Value.ToString(),
                StringComparer.Ordinal),
            Options);

    public static IReadOnlyDictionary<ActionClass, ApprovalMode> DeserializeModes(string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(json, Options)
            ?? new Dictionary<string, string>();

        return values.ToDictionary(
            item => Enum.Parse<ActionClass>(item.Key, ignoreCase: false),
            item => Enum.Parse<ApprovalMode>(item.Value, ignoreCase: false));
    }
}