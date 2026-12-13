import { useEffect, useState } from 'react';

import { Alert, Card, Descriptions, Typography } from 'antd';
import { Route, Routes } from 'react-router-dom';

import { apiGet } from './api/client';
import type { AuthConfig } from './api/types';

const { Title, Paragraph } = Typography;

/**
 * Placeholder shell proving the toolchain end to end: it probes the public
 * `GET /auth/config` endpoint through the Vite dev proxy / reverse proxy.
 * Real pages land from #223 onwards.
 */
function ShellProbe() {
  const [config, setConfig] = useState<AuthConfig | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    apiGet<AuthConfig>('/auth/config', controller.signal)
      .then(setConfig)
      .catch((caught: unknown) => {
        if (!controller.signal.aborted) {
          setError(caught instanceof Error ? caught.message : 'API probe failed.');
        }
      });
    return () => controller.abort();
  }, []);

  return (
    <main style={{ padding: 24 }}>
      <Title level={2}>TREX</Title>
      <Paragraph>Standalone React + Ant Design frontend (scaffold).</Paragraph>
      {error !== null ? (
        <Alert
          type="warning"
          showIcon
          message="API configuration probe failed"
          description={error}
        />
      ) : (
        <Card title="Auth configuration" style={{ maxWidth: 520 }}>
          <Descriptions column={1} size="small" bordered={false}>
            <Descriptions.Item label="Local accounts enabled">
              {config ? String(config.localAccountsEnabled) : '…'}
            </Descriptions.Item>
            <Descriptions.Item label="OIDC enabled">
              {config ? String(config.oidcEnabled) : '…'}
            </Descriptions.Item>
          </Descriptions>
        </Card>
      )}
    </main>
  );
}

export default function App() {
  return (
    <Routes>
      <Route path="/" element={<ShellProbe />} />
      <Route path="*" element={<ShellProbe />} />
    </Routes>
  );
}
