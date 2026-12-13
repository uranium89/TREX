import { ApiError, apiGet, apiSend } from './client';
import type { AuthConfig, LoginResponse, SessionUser } from './types';

/** Public auth discovery (`GET /auth/config`); see ADR 0046. */
export function getAuthConfig(signal?: AbortSignal): Promise<AuthConfig> {
  return apiGet<AuthConfig>('/auth/config', signal);
}

/** Current session, or `null` when unauthenticated (401). */
export async function getMe(signal?: AbortSignal): Promise<SessionUser | null> {
  try {
    return await apiGet<SessionUser>('/auth/me', signal);
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) {
      return null;
    }

    throw error;
  }
}

export function loginAccount(
  email: string,
  password: string
): Promise<LoginResponse> {
  return apiSend<LoginResponse>('POST', '/auth/accounts/login', { email, password });
}

export function exchangeOidcToken(idToken: string): Promise<LoginResponse> {
  return apiSend<LoginResponse>('POST', '/auth/oidc/exchange', { idToken });
}

export function changePassword(
  currentPassword: string,
  newPassword: string
): Promise<void> {
  return apiSend<void>('POST', '/auth/accounts/change-password', {
    currentPassword,
    newPassword
  });
}

export function logout(): Promise<void> {
  return apiSend<void>('POST', '/auth/logout');
}
