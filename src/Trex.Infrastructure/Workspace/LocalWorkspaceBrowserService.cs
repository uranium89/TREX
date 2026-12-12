using System.Security.Cryptography;
using System.Text;

using Trex.Application.Workspace;
using Trex.Infrastructure.Observability;

namespace Trex.Infrastructure.Workspace;

/// <summary>
/// Strictly sandboxed read-only workspace browser. Tenant roots are hashed so path inputs
/// cannot influence directory layout; every resolved path must remain inside the engagement
/// root and symlinks are refused.
/// </summary>
public sealed class LocalWorkspaceBrowserService(WorkspaceBrowseOptions options)
    : IWorkspaceBrowserService
{
    private const int MaxPreviewBytes = 256 * 1024;

    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".pdf", ".zip", ".gz", ".tgz",
        ".exe", ".dll", ".bin", ".woff", ".woff2", ".ttf", ".mp4", ".mov"
    };

    private readonly string _root = Path.GetFullPath(
        string.IsNullOrWhiteSpace(options.RootDirectory)
            ? Path.Combine(Path.GetTempPath(), "trex-workspace")
            : options.RootDirectory);

    public Task<IReadOnlyList<WorkspaceEntry>> ListAsync(
        string tenantId,
        Guid engagementId,
        string? relativePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = ResolveDirectory(tenantId, engagementId, relativePath);
        if (!Directory.Exists(directory))
        {
            return Task.FromResult<IReadOnlyList<WorkspaceEntry>>([]);
        }

        var baseDirectory = EngagementRoot(tenantId, engagementId);
        var entries = new List<WorkspaceEntry>();
        foreach (var entry in new DirectoryInfo(directory)
            .EnumerateFileSystemInfos()
            .OrderByDescending(item => item is DirectoryInfo)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (entry.LinkTarget is not null)
            {
                continue;
            }

            var relative = Path.GetRelativePath(baseDirectory, entry.FullName)
                .Replace(Path.DirectorySeparatorChar, '/');
            entries.Add(new WorkspaceEntry(
                entry.Name,
                relative,
                entry is DirectoryInfo,
                entry is FileInfo file ? file.Length : 0,
                entry.LastWriteTimeUtc));
        }

        return Task.FromResult<IReadOnlyList<WorkspaceEntry>>(entries);
    }

    public async Task<WorkspacePreview?> PreviewAsync(
        string tenantId,
        Guid engagementId,
        string? relativePath,
        CancellationToken cancellationToken = default)
    {
        var file = ResolveFile(tenantId, engagementId, relativePath);
        if (!File.Exists(file))
        {
            return null;
        }

        var info = new FileInfo(file);
        var baseDirectory = EngagementRoot(tenantId, engagementId);
        var relative = Path.GetRelativePath(baseDirectory, file)
            .Replace(Path.DirectorySeparatorChar, '/');
        if (BinaryExtensions.Contains(info.Extension))
        {
            return new WorkspacePreview(relative, string.Empty, info.Length, false, true, false);
        }

        var length = (int)Math.Min(info.Length, MaxPreviewBytes);
        var buffer = new byte[length];
        await using (var stream = new FileStream(
            file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true))
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, length), cancellationToken)
                .ConfigureAwait(false);
            if (Array.IndexOf(buffer, (byte)0, 0, Math.Max(0, Math.Min(read, 8192))) >= 0)
            {
                return new WorkspacePreview(relative, string.Empty, info.Length, false, true, false);
            }

            length = read;
        }

        var text = Encoding.UTF8.GetString(buffer, 0, length);
        var redactedText = SensitiveDataRedactor.Redact(text) ?? string.Empty;
        return new WorkspacePreview(
            relative,
            redactedText,
            info.Length,
            info.Length > MaxPreviewBytes,
            false,
            !string.Equals(redactedText, text, StringComparison.Ordinal));
    }

    private string ResolveDirectory(string tenantId, Guid engagementId, string? relativePath)
    {
        var path = ResolvePath(tenantId, engagementId, relativePath);
        if (Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is not null)
        {
            throw new WorkspaceAccessDeniedException("Workspace symlinks are not browsable.");
        }

        return path;
    }

    private string ResolveFile(string tenantId, Guid engagementId, string? relativePath)
    {
        var path = ResolvePath(tenantId, engagementId, relativePath);
        if (File.Exists(path))
        {
            var info = new FileInfo(path);
            var final = info.ResolveLinkTarget(returnFinalTarget: true);
            if (info.LinkTarget is not null || final is not null)
            {
                throw new WorkspaceAccessDeniedException("Workspace symlinks are not readable.");
            }
        }

        return path;
    }

    private string ResolvePath(string tenantId, Guid engagementId, string? relativePath)
    {
        var baseDirectory = EngagementRoot(tenantId, engagementId);
        var requested = relativePath?.Replace('\\', '/').Trim() ?? string.Empty;
        if (requested.Contains('\0', StringComparison.Ordinal)
            || Path.IsPathRooted(requested)
            || requested.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(part => part == ".."))
        {
            throw new WorkspaceAccessDeniedException("Path traversal is not allowed.");
        }

        var target = Path.GetFullPath(Path.Combine(
            baseDirectory,
            requested.Replace('/', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (!target.Equals(baseDirectory, comparison)
            && !target.StartsWith(baseDirectory + Path.DirectorySeparatorChar, comparison))
        {
            throw new WorkspaceAccessDeniedException("Path escapes the engagement workspace.");
        }

        return target;
    }

    private string EngagementRoot(string tenantId, Guid engagementId)
    {
        var tenantSegment = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(tenantId.Trim())))[..16];
        return Path.Combine(_root, tenantSegment, engagementId.ToString("D"));
    }
}