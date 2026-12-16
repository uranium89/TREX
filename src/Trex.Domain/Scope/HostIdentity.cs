using System.Net;

namespace Trex.Domain.Scope;

/// <summary>
/// Canonical per-host identity used by rate, burst, and concurrency controls. Normalization
/// is deterministic so lookalike spellings cannot create extra buckets.
/// </summary>
public static class HostIdentity
{
    public static string Normalize(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host, nameof(host));

        var trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            trimmed = trimmed[1..^1];
        }

        // IPv6 zone ids (%eth0) depend on the local host and are not part of the address.
        var zone = trimmed.IndexOf('%');
        if (zone >= 0)
        {
            trimmed = trimmed[..zone];
        }

        if (trimmed.Length == 0
            || trimmed.Contains("://", StringComparison.Ordinal)
            || trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('@', StringComparison.Ordinal)
            || trimmed.Contains('?', StringComparison.Ordinal)
            || trimmed.Contains('#', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException(
                "A host identity must be one concrete host or IP literal.",
                nameof(host));
        }

        if (IPAddress.TryParse(trimmed, out var address))
        {
            return NormalizeAddress(address).ToString().ToLowerInvariant();
        }

        if (trimmed.EndsWith('.'))
        {
            trimmed = trimmed[..^1];
        }

        if (trimmed.Length is 0 or > 253)
        {
            throw new ArgumentException("The host name length is invalid.", nameof(host));
        }

        foreach (var label in trimmed.Split('.'))
        {
            if (label.Length is 0 or > 63
                || label[0] == '-'
                || label[^1] == '-'
                || label.Any(character =>
                    !char.IsAsciiLetterOrDigit(character) && character != '-'))
            {
                throw new ArgumentException(
                    "The host name contains an invalid label.",
                    nameof(host));
            }
        }

        return trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Canonicalizes an address so lookalike spellings match one rule: IPv4-mapped, NAT64
    /// (64:ff9b::/96) and 6to4 (2002::/16) forms resolve to the embedded IPv4 address.
    /// </summary>
    public static IPAddress NormalizeAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4();
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return address;
        }

        var bytes = address.GetAddressBytes();
        if (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xff && bytes[3] == 0x9b
            && !bytes.AsSpan(4, 8).ContainsAnyExcept((byte)0))
        {
            return new IPAddress(bytes.AsSpan(12, 4));
        }

        if (bytes[0] == 0x20 && bytes[1] == 0x02)
        {
            return new IPAddress(bytes.AsSpan(2, 4));
        }

        return address;
    }
}