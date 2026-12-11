using System.Net;
using System.Text.RegularExpressions;

using Trex.Domain.Scope;

namespace Trex.Domain.Graph;

/// <summary>
/// A discovered asset. Identity is deterministic from engagement + type + canonical value;
/// parent/relationship context is represented by edges, not by model-chosen ids.
/// </summary>
public sealed partial record Asset
{
    private Asset(
        Guid id,
        string tenantId,
        Guid engagementId,
        AssetType type,
        string value,
        string source,
        string? provenance,
        DateTimeOffset discoveredAtUtc)
    {
        Id = id;
        TenantId = tenantId;
        EngagementId = engagementId;
        Type = type;
        Value = value;
        Source = source;
        Provenance = provenance;
        DiscoveredAtUtc = discoveredAtUtc;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public AssetType Type { get; }

    public string Value { get; }

    public string Source { get; }

    public string? Provenance { get; }

    public DateTimeOffset DiscoveredAtUtc { get; }

    public static Asset Create(
        string tenantId,
        Guid engagementId,
        AssetType type,
        string value,
        string source,
        string? provenance,
        DateTimeOffset discoveredAtUtc)
    {
        ValidateCommon(tenantId, source, provenance);
        var canonical = Canonicalize(type, value);
        var id = GraphIdentity.Create(tenantId, engagementId.ToString("D"), "asset", type.ToString(), canonical);

        return new Asset(
            id,
            tenantId.Trim(),
            engagementId,
            type,
            canonical,
            source.Trim(),
            string.IsNullOrWhiteSpace(provenance) ? null : provenance.Trim(),
            discoveredAtUtc.ToUniversalTime());
    }

    public static Asset Rehydrate(
        Guid id,
        string tenantId,
        Guid engagementId,
        AssetType type,
        string value,
        string source,
        string? provenance,
        DateTimeOffset discoveredAtUtc) =>
        new(id, tenantId, engagementId, type, value, source, provenance, discoveredAtUtc.ToUniversalTime());

    private static string Canonicalize(AssetType type, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, nameof(value));
        var trimmed = value.Trim();

        return type switch
        {
            AssetType.Host => CanonicalHost(trimmed),
            AssetType.IpAddress => CanonicalIp(trimmed),
            AssetType.Port => CanonicalPort(trimmed),
            AssetType.Service => CanonicalService(trimmed),
            AssetType.Endpoint => CanonicalEndpoint(trimmed),
            _ => throw new ArgumentOutOfRangeException(nameof(type), "Unknown asset type.")
        };
    }

    private static string CanonicalHost(string value)
    {
        var rule = ScopeRule.Create(ScopeListKind.Allow, value);
        if (rule.TargetType != ScopeTargetType.Domain)
        {
            throw new ArgumentException("Host assets must be concrete domain names.", nameof(value));
        }

        return rule.Pattern;
    }

    private static string CanonicalIp(string value)
    {
        if (!IPAddress.TryParse(value, out var address))
        {
            throw new ArgumentException("IP assets must be valid IPv4/IPv6 addresses.", nameof(value));
        }

        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }

    private static string CanonicalPort(string value)
    {
        if (!int.TryParse(value, out var port) || port is < 1 or > 65535)
        {
            throw new ArgumentException("Port assets must be between 1 and 65535.", nameof(value));
        }

        return port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string CanonicalService(string value)
    {
        if (value.Length > 100 || !ServiceRegex().IsMatch(value))
        {
            throw new ArgumentException("Service assets must be simple registry identifiers.", nameof(value));
        }

        return value.ToLowerInvariant();
    }

    private static string CanonicalEndpoint(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("Endpoint assets must be credential-free http(s) URLs.", nameof(value));
        }

        var canonical = uri.GetLeftPart(UriPartial.Path);
        if (canonical.Length > 500)
        {
            throw new ArgumentException("Endpoint asset is too long.", nameof(value));
        }

        return canonical;
    }

    private static void ValidateCommon(string tenantId, string source, string? provenance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(source, nameof(source));
        if (tenantId.Trim().Length > 64)
        {
            throw new ArgumentException("tenantId is too long.", nameof(tenantId));
        }

        if (source.Trim().Length > 200)
        {
            throw new ArgumentException("source is too long.", nameof(source));
        }

        if (provenance is not null && provenance.Trim().Length > 1000)
        {
            throw new ArgumentException("provenance is too long.", nameof(provenance));
        }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,99}$", RegexOptions.CultureInvariant)]
    private static partial Regex ServiceRegex();
}