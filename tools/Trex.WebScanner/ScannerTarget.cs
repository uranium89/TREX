using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Trex.WebScanner;

/// <summary>
/// A validated http/https target. Hosts are concrete domains or IP addresses: wildcards,
/// CIDR ranges, credentials, and unicode hosts are rejected before any request is made.
/// </summary>
public sealed record ScannerTarget
{
    private ScannerTarget(string scheme, string host, int port, string path)
    {
        Scheme = scheme;
        Host = host;
        Port = port;
        Path = path;
    }

    public string Scheme { get; }

    public string Host { get; }

    public int Port { get; }

    public string Path { get; }

    public string Origin
    {
        get
        {
            var defaultPort = Scheme == "https" ? 443 : 80;
            var host = Host.Contains(':', StringComparison.Ordinal) ? $"[{Host}]" : Host;
            return Port == defaultPort
                ? $"{Scheme}://{host}"
                : string.Create(CultureInfo.InvariantCulture, $"{Scheme}://{host}:{Port}");
        }
    }

    public Uri StartUri => new(Origin + Path, UriKind.Absolute);

    public Uri ToUri(string path) => new(Origin + path, UriKind.Absolute);

    public static ScannerTarget Parse(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw new ScannerException("Tool arguments must be a JSON object.");
        }

        var host = RequiredString(arguments, "host");
        if (!int.TryParse(
                RequiredValue(arguments, "port").ToString(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var port)
            || port is < 1 or > 65535)
        {
            throw new ScannerException("Argument 'port' must be an integer between 1 and 65535.");
        }

        var scheme = OptionalString(arguments, "scheme") ?? "http";
        scheme = scheme.ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        {
            throw new ScannerException("Argument 'scheme' must be http or https.");
        }

        var path = OptionalString(arguments, "path") ?? "/";
        ValidateHost(host);
        ValidatePath(path);

        return new ScannerTarget(scheme, host.ToLowerInvariant(), port, path);
    }

    public static IReadOnlyList<string> ValidateHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 253)
        {
            throw new ScannerException("The target host is missing or too long.");
        }

        var value = host.Trim().Trim('[', ']');
        if (value.Contains("://", StringComparison.Ordinal)
            || value.Contains('@', StringComparison.Ordinal)
            || value.Contains('*', StringComparison.Ordinal)
            || value.Contains('/', StringComparison.Ordinal)
            || value.Any(char.IsWhiteSpace))
        {
            throw new ScannerException("The target host is not a concrete domain or IP address.");
        }

        if (!value.All(char.IsAscii))
        {
            throw new ScannerException("The target host must be ASCII (punycode) form.");
        }

        if (IPAddress.TryParse(value, out _))
        {
            return [];
        }

        var labels = value.TrimEnd('.').Split('.');
        if (labels.Length < 2)
        {
            throw new ScannerException("The target host must be a fully-qualified domain name.");
        }

        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63
                || label[0] == '-'
                || label[^1] == '-'
                || label.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
            {
                throw new ScannerException("The target host contains an invalid DNS label.");
            }
        }

        return labels;
    }

    public static void ValidatePath(string path)
    {
        if (string.IsNullOrEmpty(path)
            || path.Length > 1024
            || !path.StartsWith('/')
            || path.StartsWith("//", StringComparison.Ordinal)
            || path.Contains('#')
            || path.Any(char.IsControl))
        {
            throw new ScannerException("Argument 'path' must be a bounded absolute path.");
        }
    }

    private static string RequiredString(JsonElement arguments, string name)
    {
        var value = RequiredValue(arguments, name);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new ScannerException($"Argument '{name}' must be a non-empty string.");
        }

        return value.GetString()!.Trim();
    }

    private static JsonElement RequiredValue(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out var value)
            ? value
            : throw new ScannerException($"Argument '{name}' is required.");

    private static string? OptionalString(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}