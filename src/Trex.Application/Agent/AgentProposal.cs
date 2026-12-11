using System.Text.Json;
using System.Text.RegularExpressions;

using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Application.Agent;

public enum ProposedIntentKind
{
    Recon,
    Verify,
    Report,
    WrapUp
}

public sealed record ProposedIntent(
    ProposedIntentKind Kind,
    string Goal,
    string? TargetHost,
    int? TargetPort,
    string? ActionName,
    ActionClass? ActionClass,
    string Rationale);

public sealed record ProposedToolCall(
    string Tool,
    JsonElement Arguments);

public sealed record AgentProposal(
    int Version,
    string Rationale,
    IReadOnlyList<ProposedIntent> Intents,
    IReadOnlyList<ProposedToolCall> ToolCalls);

public sealed class ProposalValidationException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Strict parser for model proposals. Unknown properties, duplicate fields, oversized values,
/// malformed targets, and unknown classes are rejected. Authorization fields are not part of
/// the schema and are never read from model output.
/// </summary>
public static partial class AgentProposalParser
{
    private const int MaxJsonBytes = 64 * 1024;
    private const int MaxRationaleLength = 2000;
    private const int MaxIntents = 20;
    private const int MaxToolCalls = 20;
    private const int MaxGoalLength = 1000;
    private const int MaxArgumentsBytes = 16 * 1024;

    public static AgentProposal Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json, nameof(json));
        if (json.Length > MaxJsonBytes)
        {
            throw new ProposalValidationException("Model proposal is too large.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(
                json,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                    MaxDepth = 32
                });
        }
        catch (JsonException exception)
        {
            throw new ProposalValidationException("Model proposal is not valid JSON.", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            RequireObject(root);
            var properties = ReadProperties(root, "proposal");
            EnsureKnown(properties, "proposal", ["version", "rationale", "intents", "toolCalls"]);

            var version = RequireInt(properties, "version", "proposal");
            if (version != 1)
            {
                throw new ProposalValidationException($"Unsupported proposal version {version}.");
            }

            var rationale = RequireString(properties, "rationale", "proposal", MaxRationaleLength);
            var intents = ParseIntents(RequireArray(properties, "intents", "proposal"));
            var toolCalls = properties.ContainsKey("toolCalls")
                ? ParseToolCalls(RequireArray(properties, "toolCalls", "proposal"))
                : [];

            return new AgentProposal(version, rationale, intents, toolCalls);
        }
    }

    private static List<ProposedIntent> ParseIntents(JsonElement element)
    {
        if (element.GetArrayLength() > MaxIntents)
        {
            throw new ProposalValidationException($"Proposal cannot contain more than {MaxIntents} intents.");
        }

        var result = new List<ProposedIntent>();
        foreach (var item in element.EnumerateArray())
        {
            RequireObject(item);
            var properties = ReadProperties(item, "intent");
            EnsureKnown(properties, "intent", ["kind", "goal", "target", "action", "rationale"]);

            var kindText = RequireString(properties, "kind", "intent", 20);
            if (!Enum.TryParse<ProposedIntentKind>(kindText, ignoreCase: false, out var kind)
                || !Enum.IsDefined(kind))
            {
                throw new ProposalValidationException($"Unknown intent kind '{kindText}'.");
            }

            var goal = RequireString(properties, "goal", "intent", MaxGoalLength);
            var rationale = RequireString(properties, "rationale", "intent", MaxRationaleLength);
            string? targetHost = null;
            int? targetPort = null;
            string? actionName = null;
            ActionClass? actionClass = null;

            if (properties.TryGetValue("target", out var targetElement))
            {
                RequireObject(targetElement);
                var target = ReadProperties(targetElement, "target");
                EnsureKnown(target, "target", ["host", "port"]);
                var host = RequireString(target, "host", "target", 253);
                var port = RequireInt(target, "port", "target");
                try
                {
                    var normalized = ScopeTarget.Create(host, port);
                    targetHost = normalized.Host;
                    targetPort = normalized.Port;
                }
                catch (ArgumentException exception)
                {
                    throw new ProposalValidationException("Intent target is malformed.", exception);
                }
            }

            if (properties.TryGetValue("action", out var actionElement))
            {
                RequireObject(actionElement);
                var action = ReadProperties(actionElement, "action");
                EnsureKnown(action, "action", ["name", "class"]);
                var name = RequireString(action, "name", "action", 200);
                if (!ActionNameRegex().IsMatch(name))
                {
                    throw new ProposalValidationException($"Invalid action name '{name}'.");
                }

                var classText = RequireString(action, "class", "action", 30);
                if (!Enum.TryParse<ActionClass>(classText, ignoreCase: false, out var parsedClass)
                    || !Enum.IsDefined(parsedClass))
                {
                    throw new ProposalValidationException($"Unknown action class '{classText}'.");
                }

                actionName = name;
                actionClass = parsedClass;
            }

            if ((targetHost is null) != (actionName is null))
            {
                throw new ProposalValidationException(
                    "An intent must provide both target and action, or neither.");
            }

            result.Add(new ProposedIntent(kind, goal, targetHost, targetPort, actionName, actionClass, rationale));
        }

        return result;
    }

    private static List<ProposedToolCall> ParseToolCalls(JsonElement element)
    {
        if (element.GetArrayLength() > MaxToolCalls)
        {
            throw new ProposalValidationException($"Proposal cannot contain more than {MaxToolCalls} tool calls.");
        }

        var result = new List<ProposedToolCall>();
        foreach (var item in element.EnumerateArray())
        {
            RequireObject(item);
            var properties = ReadProperties(item, "toolCall");
            EnsureKnown(properties, "toolCall", ["tool", "arguments"]);
            var tool = RequireString(properties, "tool", "toolCall", 200);
            if (!ToolNameRegex().IsMatch(tool))
            {
                throw new ProposalValidationException($"Invalid tool name '{tool}'.");
            }

            if (!properties.TryGetValue("arguments", out var arguments)
                || arguments.ValueKind != JsonValueKind.Object)
            {
                throw new ProposalValidationException("Tool-call arguments must be a JSON object.");
            }

            if (arguments.GetRawText().Length > MaxArgumentsBytes)
            {
                throw new ProposalValidationException("Tool-call arguments are too large.");
            }

            result.Add(new ProposedToolCall(tool, arguments.Clone()));
        }

        return result;
    }

    private static Dictionary<string, JsonElement> ReadProperties(JsonElement element, string location)
    {
        var properties = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!properties.TryAdd(property.Name, property.Value))
            {
                throw new ProposalValidationException(
                    $"Duplicate property '{property.Name}' in {location}.");
            }
        }

        return properties;
    }

    private static void EnsureKnown(
        Dictionary<string, JsonElement> properties,
        string location,
        IReadOnlyCollection<string> allowed)
    {
        foreach (var property in properties.Keys)
        {
            if (!allowed.Contains(property, StringComparer.Ordinal))
            {
                throw new ProposalValidationException(
                    $"Unknown property '{property}' in {location}; model output cannot set authority fields.");
            }
        }
    }

    private static void RequireObject(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ProposalValidationException("Proposal elements must be JSON objects.");
        }
    }

    private static JsonElement RequireArray(
        Dictionary<string, JsonElement> properties,
        string name,
        string location)
    {
        if (!properties.TryGetValue(name, out var element) || element.ValueKind != JsonValueKind.Array)
        {
            throw new ProposalValidationException($"{location}.{name} must be an array.");
        }

        return element;
    }

    private static string RequireString(
        Dictionary<string, JsonElement> properties,
        string name,
        string location,
        int maxLength)
    {
        if (!properties.TryGetValue(name, out var element)
            || element.ValueKind != JsonValueKind.String)
        {
            throw new ProposalValidationException($"{location}.{name} must be a string.");
        }

        var value = element.GetString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
        {
            throw new ProposalValidationException($"{location}.{name} has an invalid length.");
        }

        return value;
    }

    private static int RequireInt(
        Dictionary<string, JsonElement> properties,
        string name,
        string location)
    {
        if (!properties.TryGetValue(name, out var element) || !element.TryGetInt32(out var value))
        {
            throw new ProposalValidationException($"{location}.{name} must be an integer.");
        }

        return value;
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex ActionNameRegex();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex ToolNameRegex();
}