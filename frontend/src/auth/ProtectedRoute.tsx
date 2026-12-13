import type { ReactNode } from 'react';

import { Spin } from 'antd';
import { Navigate, useLocation } from 'react-router-dom';

import { useAuth, useHasDevFallbackIdentity } from './AuthContext';

/**
 * Session guard: unauthenticated operators are redirected to `/login`
 * (preserving the intended destination), except when the API reports the
 * development header fallback, where the server-side fallback identity
 * still applies. Authorization itself is always enforced by Trex.Api.
 */
export default function ProtectedRoute({ children }: { children: ReactNode }) {
  const { session, loading } = useAuth();
  const hasDevFallback = useHasDevFallbackIdentity();
  const location = useLocation();

  if (loading) {
    return (
      <div
        role="status"
        aria-live="polite"
        style={{ display: 'flex', justifyContent: 'center', padding: 48 }}
      >
        <Spin description="Checking session…" />
      </div>
    );
  }

  if (session === null && !hasDevFallback) {
    return (
      <Navigate
        to="/login"
        replace
        state={{ from: `${location.pathname}${location.search}` }}
      />
    );
  }

  return children;
}
