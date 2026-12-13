using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Trex.Application.Identity;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Identity;

public sealed class OidcTokenValidatorTests
{
    private const string Issuer = "https://idp.test";
    private const string Audience = "trex-api";

    [Fact]
    public async Task A_valid_token_maps_tenant_roles_and_subject()
    {
        using var rsa = RSA.Create(2048);
        var validator = CreateValidator(rsa);
        var token = CreateToken(rsa, [
            new Claim("sub", "user-1"),
            new Claim("trex_tenant", "tenant-a"),
            new Claim("roles", "Operator,Reviewer"),
            new Claim("name", "Ada")
        ]);

        var user = await validator.ValidateAsync(token);

        Assert.Equal("user-1", user.Subject);
        Assert.Equal("tenant-a", user.TenantId);
        Assert.Equal("Ada", user.DisplayName);
        Assert.Contains(TrexRole.Operator, user.Roles);
        Assert.Contains(TrexRole.Reviewer, user.Roles);
        Assert.True(user.Has(Capability.ApproveActions));
    }

    [Fact]
    public async Task A_token_without_a_recognized_role_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var validator = CreateValidator(rsa);
        var token = CreateToken(rsa, [
            new Claim("sub", "user-1"),
            new Claim("trex_tenant", "tenant-a"),
            new Claim("roles", "SuperUser")
        ]);

        await Assert.ThrowsAsync<OidcValidationException>(() => validator.ValidateAsync(token));
    }

    [Fact]
    public async Task A_token_without_a_tenant_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var validator = CreateValidator(rsa);
        var token = CreateToken(rsa, [
            new Claim("sub", "user-1"),
            new Claim("roles", "Operator")
        ]);

        await Assert.ThrowsAsync<OidcValidationException>(() => validator.ValidateAsync(token));
    }

    [Fact]
    public async Task An_expired_token_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var validator = CreateValidator(rsa);
        var token = CreateToken(
            rsa,
            [new Claim("sub", "user-1"), new Claim("trex_tenant", "tenant-a"), new Claim("roles", "Operator")],
            expires: DateTime.UtcNow.AddMinutes(-5));

        await Assert.ThrowsAsync<OidcValidationException>(() => validator.ValidateAsync(token));
    }

    [Fact]
    public async Task A_wrong_audience_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var validator = CreateValidator(rsa);
        var token = CreateToken(
            rsa,
            [new Claim("sub", "user-1"), new Claim("trex_tenant", "tenant-a"), new Claim("roles", "Operator")],
            audience: "another-api");

        await Assert.ThrowsAsync<OidcValidationException>(() => validator.ValidateAsync(token));
    }

    [Fact]
    public async Task A_tampered_token_is_rejected()
    {
        using var rsa = RSA.Create(2048);
        var validator = CreateValidator(rsa);
        var token = CreateToken(
            rsa,
            [new Claim("sub", "user-1"), new Claim("trex_tenant", "tenant-a"), new Claim("roles", "Operator")]);

        await Assert.ThrowsAsync<OidcValidationException>(
            () => validator.ValidateAsync(token + "x"));
    }

    private static OidcTokenValidator CreateValidator(RSA rsa) =>
        new(new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = Issuer,
            ValidateAudience = true,
            ValidAudience = Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new RsaSecurityKey(rsa),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.Zero
        });

    private static string CreateToken(
        RSA rsa,
        Claim[] claims,
        DateTime? expires = null,
        string audience = Audience)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-1),
            IssuedAt = now.AddMinutes(-1),
            Expires = expires ?? now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSha256)
        });
    }
}