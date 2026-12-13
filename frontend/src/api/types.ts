/** RFC 7807 ProblemDetails returned by Trex.Api for non-success responses. */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  errors?: Record<string, string[]>;
}

/** Public, non-secret sign-in discovery payload from `GET /auth/config` (ADR 0046). */
export interface AuthConfig {
  localAccountsEnabled: boolean;
  oidcEnabled: boolean;
  headerFallbackEnabled: boolean;
}

/** Authenticated session summary from `GET /auth/me` and login responses. */
export interface SessionUser {
  subject: string;
  tenantId: string;
  roles: string[];
  capabilities: string[];
}

export interface LoginResponse extends SessionUser {
  expiresAtUtc?: string;
}
