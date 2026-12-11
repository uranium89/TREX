using Trex.Application.Archive;

namespace Trex.Infrastructure.Archive;

public sealed record LocalArchiveOptions
{
    public string RootDirectory { get; init; } = string.Empty;
}

/// <summary>
/// Local filesystem archive store for development/tests and single-node deployments. Paths
/// are tenant-scoped and cannot escape the configured root. Do not use a shared unencrypted
/// volume in production.
/// </summary>
public sealed class LocalFileArchiveStore : IArchiveStore
{
    private readonly string _root;

    public LocalFileArchiveStore(LocalArchiveOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.RootDirectory);
        _root = Path.GetFullPath(options.RootDirectory);
    }

    public async Task<string> WriteAsync(
        string tenantId,
        Guid archiveId,
        byte[] ciphertext,
        CancellationToken cancellationToken = default)
    {
        ValidateTenant(tenantId);
        var relative = Path.Combine(tenantId, $"{archiveId:D}.bin");
        var path = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, ciphertext, cancellationToken).ConfigureAwait(false);
        return relative;
    }

    public async Task<byte[]> ReadAsync(
        string tenantId,
        string storagePath,
        CancellationToken cancellationToken = default)
    {
        ValidateTenant(tenantId);
        if (!storagePath.StartsWith(tenantId + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArchiveIntegrityException("Archive path does not belong to the tenant.");
        }

        return await File.ReadAllBytesAsync(Resolve(storagePath), cancellationToken)
            .ConfigureAwait(false);
    }

    public Task DeleteAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var path = Resolve(storagePath);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string Resolve(string relative)
    {
        var candidate = Path.GetFullPath(Path.Combine(_root, relative));
        var prefix = _root.EndsWith(Path.DirectorySeparatorChar)
            ? _root
            : _root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new ArchiveIntegrityException("Archive path escapes the configured root.");
        }

        return candidate;
    }

    private static void ValidateTenant(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (tenantId.Any(character => !char.IsAsciiLetterOrDigit(character)
            && character is not '-' and not '_'))
        {
            throw new ArgumentException("Tenant id is not safe for an archive path.", nameof(tenantId));
        }
    }
}