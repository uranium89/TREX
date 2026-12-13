import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState
} from 'react';
import type { ReactNode } from 'react';

import { getAuthConfig, getMe, logout as logoutRequest } from '../api/identity';
import type { AuthConfig, SessionUser } from '../api/types';

interface AuthContextValue {
  session: SessionUser | null;
  authConfig: AuthConfig | null;
  loading: boolean;
  refreshSession: () => Promise<void>;
  logout: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<SessionUser | null>(null);
  const [authConfig, setAuthConfig] = useState<AuthConfig | null>(null);
  const [loading, setLoading] = useState(true);
  const mounted = useRef(true);

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const refreshSession = useCallback(async () => {
    const [me, config] = await Promise.allSettled([getMe(), getAuthConfig()]);
    if (!mounted.current) {
      return;
    }

    if (me.status === 'fulfilled') {
      setSession(me.value);
    }

    if (config.status === 'fulfilled') {
      setAuthConfig(config.value);
    }

    setLoading(false);
  }, []);

  useEffect(() => {
    void refreshSession();
  }, [refreshSession]);

  const logout = useCallback(async () => {
    try {
      await logoutRequest();
    } finally {
      if (mounted.current) {
        setSession(null);
      }
    }
  }, []);

  const value = useMemo<AuthContextValue>(
    () => ({ session, authConfig, loading, refreshSession, logout }),
    [session, authConfig, loading, refreshSession, logout]
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (context === null) {
    throw new Error('useAuth must be used within AuthProvider.');
  }

  return context;
}

/**
 * True when a local development header-fallback identity may be in play:
 * the API reports the fallback enabled and there is no cookie session.
 * UI affordances may be shown, but Trex.Api still enforces authorization.
 */
export function useHasDevFallbackIdentity(): boolean {
  const { session, authConfig } = useAuth();
  return session === null && authConfig?.headerFallbackEnabled === true;
}
