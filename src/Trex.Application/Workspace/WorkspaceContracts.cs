namespace Trex.Application.Workspace;

public sealed record WorkspaceEntry(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset ModifiedAtUtc);

public sealed record WorkspacePreview(
    string RelativePath,
    string Content,
    long SizeBytes,
    bool Truncated,
    bool IsBinary,
    bool Redacted);

public sealed record WorkspaceBrowseOptions
{
    public string RootDirectory { get; init; } = string.Empty;
}

public sealed class WorkspaceAccessDeniedException(string message) : Exception(message);

public interface IWorkspaceBrowserService
{
    Task<IReadOnlyList<WorkspaceEntry>> ListAsync(
        string tenantId,
        Guid engagementId,
        string? relativePath,
        CancellationToken cancellationToken = default);

    Task<WorkspacePreview?> PreviewAsync(
        string tenantId,
        Guid engagementId,
        string? relativePath,
        CancellationToken cancellationToken = default);
}