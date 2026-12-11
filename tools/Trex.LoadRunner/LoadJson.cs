using System.Text.Json;
using System.Text.Json.Serialization;

namespace Trex.LoadRunner;

internal static class LoadJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}