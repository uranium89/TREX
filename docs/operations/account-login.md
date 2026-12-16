# Account login and recovery

TREX supports local email/password accounts alongside OpenID Connect (OIDC). Accounts are
tenant scoped; a normalized email belongs to exactly one tenant. Passwords are stored only as
versioned PBKDF2-HMAC-SHA256 hashes.

## First administrator

The initial admin is created from the `Trex.Admin` CLI. The password is read from stdin, never
from an argument, so it does not appear in shell history or the process list.

```sh
export ConnectionStrings__Trex='Host=localhost;Database=trex;Username=trex;Password=...'
printf '%s\n' "$TREX_ADMIN_PASSWORD" | \
  dotnet run --project tools/Trex.Admin -- \
  create-admin --tenant default --email admin@example.com --display-name "Initial Admin" --migrate
```

Use `--migrate` only when the database schema has not already been applied. The command prints
the account email and tenant; it never prints the password or hash.

## Sign in

Open `/login` and use **Sign in** with the account email and password. TREX sets only the
HTTP-only `trex_session` cookie. The **Use an OpenID Connect token** section remains available
for federated deployments.

Local login can be disabled with:

```yaml
environment:
  Auth__LocalAccountsEnabled: "false"
```

OIDC login continues to work when local accounts are disabled.

## Lockout and unlock

Five failed password attempts lock an account for 15 minutes. Login always returns the same
generic failure for unknown emails, wrong passwords, disabled accounts, and lockouts.

Administrators can unlock from `/system/accounts` or the CLI:

```sh
dotnet run --project tools/Trex.Admin -- unlock --tenant default --email admin@example.com
```

## Password reset

Admins issue a one-time reset token from `/system/accounts` (**Reset**) or the CLI:

```sh
dotnet run --project tools/Trex.Admin -- issue-reset --tenant default --email user@example.com
```

The token is shown **once**, expires after 30 minutes, is stored only as a SHA-256 hash, and can
be redeemed once at `/login` (or the API `POST /auth/accounts/reset-password` with `{token,
newPassword}` in the body). Issuing a new token voids every older outstanding token, and
redemption is a single conditional update, so concurrent redemptions cannot both succeed.
Redeeming it revokes all sessions for the account.

Self-service email reset is not implemented in M9; issue tokens out-of-band and never place them
in URLs or logs.

## Recovery when every admin is locked out

Use the CLI from a host with database access:

```sh
dotnet run --project tools/Trex.Admin -- unlock --tenant default --email admin@example.com
```

Because the last active administrator cannot be disabled or demoted, keep at least two admin
accounts in production.

## Security requirements

- Terminate TLS in front of the API and web host; session cookies are `Secure` outside local
  development/testing.
- Never enable `Auth:AllowHeaderFallback` on a network-exposed deployment.
- Password policy: at least 12 characters, three of lowercase/uppercase/digit/symbol, and no
  email/display-name content.
- Authentication, lockout, password changes/resets, role changes, disable/enable, and session
  revocation are written to the tamper-evident audit log.
