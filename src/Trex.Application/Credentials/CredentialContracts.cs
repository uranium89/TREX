namespace Trex.Application.Credentials;

public sealed record CredentialListItem(
    Guid Id,
    Guid EngagementId,
    string Principal,
    string TargetService,
    string CredentialKind,
    string SourceReference,
    string MaskedPreview,
    DateTimeOffset DiscoveredAtUtc);

public sealed record StoreCredentialRequest(
    Guid EngagementId,
    string Principal,
    string TargetService,
    string CredentialKind,
    string SourceReference,
    string Secret);

public interface ICredentialStore
{
    Task<IReadOnlyList<CredentialListItem>> ListAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<string?> RevealAsync(
        string tenantId,
        Guid credentialId,
        CancellationToken cancellationToken = default);

    Task<CredentialListItem> StoreAsync(
        string tenantId,
        StoreCredentialRequest request,
        CancellationToken cancellationToken = default);
}