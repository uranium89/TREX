using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

using Trex.Application.Credentials;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Governance;

/// <summary>
/// Credentials are stored encrypted with ASP.NET Data Protection. Lists only return a fixed
/// mask; plaintext is available solely through the audited reveal path.
/// </summary>
public sealed class EfCredentialStore(
    TrexDbContext dbContext,
    IDataProtectionProvider protectionProvider) : ICredentialStore
{
    public const string Mask = "••••••••";

    private readonly IDataProtector _protector =
        protectionProvider.CreateProtector("trex.engagement-credentials.v1");

    public async Task<IReadOnlyList<CredentialListItem>> ListAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var records = await dbContext.EngagementCredentials
            .AsNoTracking()
            .Where(credential => credential.TenantId == tenantId
                && credential.EngagementId == engagementId)
            .OrderByDescending(credential => credential.DiscoveredAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return records.Select(ToView).ToArray();
    }

    public async Task<string?> RevealAsync(
        string tenantId,
        Guid credentialId,
        CancellationToken cancellationToken = default)
    {
        var record = await dbContext.EngagementCredentials
            .AsNoTracking()
            .FirstOrDefaultAsync(
                credential => credential.TenantId == tenantId && credential.Id == credentialId,
                cancellationToken)
            .ConfigureAwait(false);
        return record is null ? null : _protector.Unprotect(record.ProtectedSecret);
    }

    public async Task<CredentialListItem> StoreAsync(
        string tenantId,
        StoreCredentialRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Secret);

        var record = new EngagementCredentialRecord
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EngagementId = request.EngagementId,
            Principal = request.Principal.Trim(),
            TargetService = request.TargetService.Trim(),
            CredentialKind = request.CredentialKind.Trim(),
            SourceReference = request.SourceReference.Trim(),
            ProtectedSecret = _protector.Protect(request.Secret),
            MaskedPreview = Mask,
            DiscoveredAtUtc = DateTimeOffset.UtcNow
        };
        dbContext.EngagementCredentials.Add(record);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToView(record);
    }

    private static CredentialListItem ToView(EngagementCredentialRecord record) =>
        new(
            record.Id,
            record.EngagementId,
            record.Principal,
            record.TargetService,
            record.CredentialKind,
            record.SourceReference,
            record.MaskedPreview,
            record.DiscoveredAtUtc);
}