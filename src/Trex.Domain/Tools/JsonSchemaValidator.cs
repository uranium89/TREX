using System.Text.Json;
using System.Text.RegularExpressions;

namespace Trex.Domain.Tools;

public sealed class ToolSchemaException(string message) : Exception(message);

/// <summary>
/// Small, strict JSON Schema subset used for tool parameters. Unknown schema keywords and
/// unsupported types are rejected; arguments are bounded and validated before any dispatch.
/// </summary>
public static class JsonSchemaValidator
{
    private const int MaxSchemaBytes = 32 * 1024;
    private const int MaxArgumentsBytes = 16 * 1024;
    private const int MaxDepth = 6;
    private static readonly HashSet<string> SchemaKeywords = new(StringComparer.Ordinal)
    {
        "type", "properties", "required", "additionalProperties", "enum",
        "minimum", "maximum", "minLength", "maxLength", "pattern", "description", "items"
    };

    public static void EnsureValidSchema(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object || schema.GetRawText().Length > MaxSchemaBytes)
        {
            throw new ToolSchemaException("Tool schema must be a bounded JSON object.");
        }

        ValidateSchemaObject(schema, depth: 0);
    }

    public static void ValidateArguments(JsonElement schema, JsonElement arguments)
    {
        EnsureValidSchema(schema);
        if (arguments.ValueKind != JsonValueKind.Object
            || arguments.GetRawText().Length > MaxArgumentsBytes)
        {
            throw new ToolSchemaException("Tool arguments must be a bounded JSON object.");
        }

        ValidateValue(schema, arguments, "arguments", depth: 0);
    }

    private static void ValidateSchemaObject(JsonElement schema, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new ToolSchemaException("Tool schema is too deeply nested.");
        }

        var properties = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in schema.EnumerateObject())
        {
            if (!SchemaKeywords.Contains(property.Name))
            {
                throw new ToolSchemaException($"Unsupported schema keyword '{property.Name}'.");
            }

            if (!properties.Add(property.Name))
            {
                throw new ToolSchemaException($"Duplicate schema keyword '{property.Name}'.");
            }
        }

        var type = schema.TryGetProperty("type", out var typeElement) && typeElement.ValueKind == JsonValueKind.String
            ? typeElement.GetString()
            : null;
        if (type is null || !IsSupportedType(type))
        {
            throw new ToolSchemaException("Tool schema type is required and must be supported.");
        }

        if (type == "object")
        {
            if (!schema.TryGetProperty("properties", out var childProperties)
                || childProperties.ValueKind != JsonValueKind.Object)
            {
                throw new ToolSchemaException("Object schemas require a properties object.");
            }

            var names = childProperties.EnumerateObject().Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
            if (schema.TryGetProperty("required", out var required))
            {
                if (required.ValueKind != JsonValueKind.Array)
                {
                    throw new ToolSchemaException("Schema required must be an array.");
                }

                foreach (var item in required.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String
                        || !names.Contains(item.GetString() ?? string.Empty))
                    {
                        throw new ToolSchemaException("Schema required entries must reference declared properties.");
                    }
                }
            }

            if (schema.TryGetProperty("additionalProperties", out var additional)
                && additional.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new ToolSchemaException("additionalProperties must be boolean.");
            }

            foreach (var property in childProperties.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Object)
                {
                    throw new ToolSchemaException("Property schemas must be objects.");
                }

                ValidateSchemaObject(property.Value, depth + 1);
            }
        }
        else if (schema.TryGetProperty("items", out var items))
        {
            if (items.ValueKind != JsonValueKind.Object)
            {
                throw new ToolSchemaException("Array items must be a schema object.");
            }

            ValidateSchemaObject(items, depth + 1);
        }

        ValidateBounds(schema);
    }

    private static void ValidateValue(
        JsonElement schema,
        JsonElement value,
        string path,
        int depth)
    {
        if (depth > MaxDepth)
        {
            throw new ToolSchemaException("Tool arguments are too deeply nested.");
        }

        var type = schema.GetProperty("type").GetString()!;
        if (!HasType(type, value))
        {
            throw new ToolSchemaException($"Argument '{path}' must be of type {type}.");
        }

        if (schema.TryGetProperty("enum", out var enumValues)
            && enumValues.ValueKind == JsonValueKind.Array
            && !enumValues.EnumerateArray().Any(candidate => candidate.GetRawText() == value.GetRawText()))
        {
            throw new ToolSchemaException($"Argument '{path}' is not an allowed value.");
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? string.Empty;
            if (schema.TryGetProperty("minLength", out var minLength)
                && text.Length < minLength.GetInt32())
            {
                throw new ToolSchemaException($"Argument '{path}' is too short.");
            }

            if (schema.TryGetProperty("maxLength", out var maxLength)
                && text.Length > maxLength.GetInt32())
            {
                throw new ToolSchemaException($"Argument '{path}' is too long.");
            }

            if (schema.TryGetProperty("pattern", out var pattern)
                && !Regex.IsMatch(
                    text,
                    pattern.GetString() ?? string.Empty,
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100)))
            {
                throw new ToolSchemaException($"Argument '{path}' does not match its pattern.");
            }
        }

        if (value.ValueKind is JsonValueKind.Number)
        {
            var number = value.GetDouble();
            if (schema.TryGetProperty("minimum", out var minimum) && number < minimum.GetDouble())
            {
                throw new ToolSchemaException($"Argument '{path}' is below the minimum.");
            }

            if (schema.TryGetProperty("maximum", out var maximum) && number > maximum.GetDouble())
            {
                throw new ToolSchemaException($"Argument '{path}' is above the maximum.");
            }
        }

        if (type == "object")
        {
            var properties = schema.GetProperty("properties");
            var required = schema.TryGetProperty("required", out var requiredElement)
                ? requiredElement.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var additional = schema.TryGetProperty("additionalProperties", out var additionalElement)
                && additionalElement.ValueKind == JsonValueKind.True;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var property in value.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    throw new ToolSchemaException($"Duplicate argument '{property.Name}'.");
                }

                if (!properties.TryGetProperty(property.Name, out var childSchema))
                {
                    if (!additional)
                    {
                        throw new ToolSchemaException($"Unknown argument '{property.Name}'.");
                    }

                    continue;
                }

                ValidateValue(childSchema, property.Value, $"{path}.{property.Name}", depth + 1);
            }

            foreach (var name in required)
            {
                if (!seen.Contains(name))
                {
                    throw new ToolSchemaException($"Required argument '{name}' is missing.");
                }
            }
        }

        if (type == "array" && schema.TryGetProperty("items", out var items))
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                ValidateValue(items, item, $"{path}[{index++}]", depth + 1);
            }
        }
    }

    private static void ValidateBounds(JsonElement schema)
    {
        if (schema.TryGetProperty("minLength", out var minLength) && minLength.GetInt32() < 0)
        {
            throw new ToolSchemaException("minLength must be non-negative.");
        }

        if (schema.TryGetProperty("maxLength", out var maxLength)
            && (maxLength.GetInt32() < 0 || maxLength.GetInt32() > 16_000))
        {
            throw new ToolSchemaException("maxLength is out of bounds.");
        }

        if (schema.TryGetProperty("pattern", out var pattern)
            && (pattern.ValueKind != JsonValueKind.String || pattern.GetString()!.Length > 200))
        {
            throw new ToolSchemaException("Pattern is too long or invalid.");
        }
    }

    private static bool HasType(string type, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        _ => false
    };

    private static bool IsSupportedType(string type) =>
        type is "string" or "number" or "integer" or "boolean" or "object" or "array";
}