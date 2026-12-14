import react from '@vitejs/plugin-react';
import { loadEnv } from 'vite';
import { configDefaults, defineConfig } from 'vitest/config';

// Dev-only: proxy API/auth traffic to Trex.Api so the HttpOnly session cookie
// works unchanged in local development. Optional dev identity headers are
// injected by the proxy (never by the browser client) only when explicitly
// configured via VITE_DEV_ACTOR_ID / VITE_DEV_TENANT_ID.
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');
  const target = env.VITE_API_TARGET ?? 'http://localhost:5202';
  const headers: Record<string, string> = {};
  if (env.VITE_DEV_ACTOR_ID) {
    headers['X-Actor-Id'] = env.VITE_DEV_ACTOR_ID;
  }
  if (env.VITE_DEV_TENANT_ID) {
    headers['X-Tenant-Id'] = env.VITE_DEV_TENANT_ID;
  }

  return {
    plugins: [react()],
    server: {
      port: 5173,
      proxy: {
        '/api': { target, changeOrigin: true, headers },
        '/auth': { target, changeOrigin: true, headers }
      }
    },
    test: {
      environment: 'jsdom',
      // Playwright specs (frontend/e2e) run in a real browser via
      // playwright.config.ts; Vitest must never pick them up.
      exclude: [...configDefaults.exclude, 'e2e/**'],
      setupFiles: ['./src/test/setup.ts'],
      // Ant Design rendering/motion in jsdom is slow; allow generous findBy waits.
      testTimeout: 120000
    }
  };
});
