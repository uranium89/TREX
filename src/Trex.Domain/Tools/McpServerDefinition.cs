namespace Trex.Domain.Tools;

/// <summary>
/// A persistent MCP server endpoint. Registration/change is human-approved and audited.
/// Model output cannot create or mutate servers.
/// </summary>
public sealed record McpServerDefinition
{
    private McpServerDefinition(
        Guid id,
        string tenantId,
        string name,
        Uri endpoint,
        int version,
        bool isEnabled,
        long revision,
        string approvedBy,
        DateTimeOffset approvedAtUtc,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        TenantId = tenantId;
        Name = name;
        Endpoint = endpoint;
        Version = version;
        IsEnabled = isEnabled;
        Revision = revision;
        ApprovedBy = approvedBy;
        ApprovedAtUtc = approvedAtUtc;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }

    public string TenantId { get; }

    public string Name { get; }

    public Uri Endpoint { get; }

    public int Version { get; }

    public bool IsEnabled { get; private set; }

    public long Revision { get; private set; }

    public string ApprovedBy { get; }

    public DateTimeOffset ApprovedAtUtc { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public static McpServerDefinition Create(
        string tenantId,
        string name,
        string endpoint,
        int version,
        bool isEnabled,
        string approvedBy,
        DateTimeOffset approvedAtUtc,
        Guid? id = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));
        ArgumentException.ThrowIfNullOrWhiteSpace(approvedBy, nameof(approvedBy));
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        if (name.Trim().Length > 200)
        {
            throw new ArgumentException("MCP server name is too long.", nameof(name));
        }

        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("MCP endpoint must be a credential-free http(s) URL.", nameof(endpoint));
        }

        return new McpServerDefinition(
            id ?? Guid.NewGuid(),
            tenantId.Trim(),
            name.Trim(),
            uri,
            version,
            isEnabled,
            0,
            approvedBy.Trim(),
            approvedAtUtc.ToUniversalTime(),
            approvedAtUtc.ToUniversalTime());
    }

    public static McpServerDefinition Rehydrate(
        Guid id,
        string tenantId,
        string name,
        Uri endpoint,
        int version,
        bool isEnabled,
        long revision,
        string approvedBy,
        DateTimeOffset approvedAtUtc,
        DateTimeOffset createdAtUtc) =>
        new(
            id,
            tenantId,
            name,
            endpoint,
            version,
            isEnabled,
            revision,
            approvedBy,
            approvedAtUtc.ToUniversalTime(),
            createdAtUtc.ToUniversalTime());

    public McpServerDefinition SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        Revision++;
        return this;
    }
}