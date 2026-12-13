using Trex.Application.Identity;

using Trex.Domain.Identity;
namespace Trex.Api.Tests;

/// <summary>Deterministic OIDC validator for API tests; no external IdP or network.</summary>
public sealed class StubOidcTokenValidator : IOidcTokenValidator
{
    public Task<AuthenticatedUser> ValidateAsync(
        string idToken,
        CancellationToken cancellationToken = default) =>
        idToken switch
        {
            "admin-token" => Task.FromResult(
                AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin], "Admin")),
            "operator-token" => Task.FromResult(
                AuthenticatedUser.Create("operator-1", "tenant-a", [TrexRole.Operator], "Operator")),
            "auditor-token" => Task.FromResult(
                AuthenticatedUser.Create("auditor-1", "tenant-a", [TrexRole.Auditor], "Auditor")),
            _ => throw new OidcValidationException("Unknown test token.")
        };
}