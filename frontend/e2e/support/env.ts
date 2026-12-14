/**
 * Seeded E2E accounts and endpoints (M14, #270).
 *
 * Values come from the environment exported by `deploy/e2e/run.sh`; the
 * fallbacks below are the same synthetic throwaway defaults the runner
 * seeds into a disposable database that is destroyed on exit. They are
 * never production credentials and must never be reused outside E2E.
 */
export interface E2eCredentials {
  email: string;
  password: string;
}

export interface E2eEnv {
  baseUrl: string;
  apiUrl: string;
  tenant: string;
  otherTenant: string;
  admin: E2eCredentials;
  operator: E2eCredentials;
  other: E2eCredentials;
}

function value(name: string, fallback: string): string {
  return process.env[name] ?? fallback;
}

export const e2e: E2eEnv = {
  baseUrl: value('PLAYWRIGHT_BASE_URL', 'http://127.0.0.1:15173'),
  apiUrl: value('TREX_E2E_API_URL', 'http://127.0.0.1:5202'),
  tenant: value('TREX_E2E_TENANT', 'default'),
  otherTenant: value('TREX_E2E_OTHER_TENANT', 'e2e-other'),
  admin: {
    email: value('TREX_E2E_ADMIN_EMAIL', 'e2e-admin@example.com'),
    password: value('TREX_E2E_ADMIN_PASSWORD', 'E2e-Harbor-Cobalt-9!')
  },
  operator: {
    email: value(
      'TREX_E2E_OPERATOR_EMAIL',
      'e2e-operator@example.com'
    ),
    password: value(
      'TREX_E2E_OPERATOR_PASSWORD',
      'E2e-Summit-Velvet-9!'
    )
  },
  other: {
    email: value('TREX_E2E_OTHER_EMAIL', 'e2e-other@example.com'),
    password: value('TREX_E2E_OTHER_PASSWORD', 'E2e-Birch-Lantern-9!')
  }
};

/**
 * Specs that need seeded accounts call this first. In compose mode
 * (`./deploy/e2e/run.sh`) `PLAYWRIGHT_BASE_URL` is always set. In
 * local-dev mode the developer must have started the API + seeded the
 * same accounts (see frontend/e2e/README.md). The error names the
 * missing setup only — never secret values.
 */
export function requireSeededAccountMode(): void {
  if (process.env.PLAYWRIGHT_BASE_URL) {
    return;
  }

  throw new Error(
    'Seeded E2E accounts require the compose stack from deploy/e2e/run.sh ' +
      '(PLAYWRIGHT_BASE_URL is not set). For local-dev mode, start Trex.Api ' +
      'and seed the accounts documented in frontend/e2e/README.md first.'
  );
}
