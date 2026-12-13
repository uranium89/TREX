import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Space,
  Table,
  Typography
} from 'antd';

import {
  getSharedBrowserStatus,
  handbackSharedBrowser,
  listSharedBrowserSessions,
  takeoverSharedBrowser
} from '../../api/operations';
import type {
  SharedBrowserSession,
  SharedBrowserStatus
} from '../../api/types';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc, shortId } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

export default function SharedBrowserPage() {
  const { message } = App.useApp();
  const [status, setStatus] = useState<SharedBrowserStatus | null>(null);
  const [sessions, setSessions] = useState<SharedBrowserSession[]>([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const loadedStatus = await getSharedBrowserStatus(signal);
        if (signal?.aborted) {
          return;
        }

        setStatus(loadedStatus);
        if (loadedStatus.enabled) {
          setSessions(await listSharedBrowserSessions(signal));
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'Shared Browser configuration could not be checked.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    []
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function handleTakeover(session: SharedBrowserSession): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const sharedLock = await takeoverSharedBrowser(session.id);
      const text = `Takeover acquired until ${formatUtc(sharedLock.expiresAtUtc)}.`;
      setStatusMessage(text);
      message.success(text);
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'Takeover failed.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleHandback(session: SharedBrowserSession): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      await handbackSharedBrowser(session.id);
      setStatusMessage('Browser control handed back.');
      message.success('Browser control handed back.');
      await load();
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'Handback failed.'
      );
    } finally {
      setBusy(false);
    }
  }

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div>
          <Title level={2} style={{ margin: 0 }}>
            Shared Browser
          </Title>
          <Paragraph type="secondary" style={{ marginBottom: 0 }}>
            Opt-in, operator-controlled live view. TREX does not spoof automation
            signals, solve CAPTCHAs, or bypass 2FA; an operator takes over manually
            and hands control back.
          </Paragraph>
        </div>

        {statusMessage !== null ? (
          <p role="status" aria-live="polite" className="sr-only">
            {statusMessage}
          </p>
        ) : null}

        {status === null && error === null ? (
          <PageSkeleton rows={3} label="Checking Shared Browser configuration…" />
        ) : error !== null && status === null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : status !== null && !status.enabled ? (
          <Alert
            type="info"
            showIcon
            role="alert"
            title="Disabled by configuration."
            description={
              <>
                Set <Text code>Trex:SharedBrowser:Enabled=true</Text> only where
                operator takeover is approved. Session and takeover endpoints fail
                closed with 503.
              </>
            }
          />
        ) : (
          <>
            {error !== null ? (
              <Alert type="error" showIcon role="alert" title={error} />
            ) : null}
            <Space>
              <Button onClick={() => void load()} disabled={loading || busy}>
                Refresh
              </Button>
            </Space>
            {sessions.length === 0 ? (
              <Alert
                type="info"
                showIcon
                title="No active browser sessions."
              />
            ) : (
              <Card title="Active browser sessions">
                <Table<SharedBrowserSession>
                  rowKey="id"
                  aria-label="Active browser sessions"
                  size="small"
                  pagination={false}
                  dataSource={sessions}
                  columns={[
                    {
                      title: 'Engagement',
                      dataIndex: 'engagementId',
                      key: 'engagementId',
                      render: (value: string) => shortId(value)
                    },
                    {
                      title: 'Target',
                      key: 'target',
                      render: (_value: unknown, session) =>
                        `${session.targetHost}:${session.targetPort}`
                    },
                    {
                      title: 'Started by',
                      dataIndex: 'startedBy',
                      key: 'startedBy'
                    },
                    {
                      title: 'State',
                      dataIndex: 'state',
                      key: 'state',
                      render: (value: string) => (
                        <StatusBadge status={value} />
                      )
                    },
                    {
                      title: 'Lock',
                      key: 'lock',
                      render: (_value: unknown, session) =>
                        session.lockedBy === null ? (
                          <Text type="secondary">Unlocked</Text>
                        ) : (
                          <span>
                            {session.lockedBy} until{' '}
                            {session.lockExpiresAtUtc
                              ? formatUtc(session.lockExpiresAtUtc)
                              : ''}
                          </span>
                        )
                    },
                    {
                      title: 'Action',
                      key: 'actions',
                      render: (_value: unknown, session) =>
                        session.lockedBy === null ? (
                          <Button
                            size="small"
                            disabled={busy}
                            onClick={() => void handleTakeover(session)}
                          >
                            Take over
                          </Button>
                        ) : (
                          <Button
                            size="small"
                            disabled={busy}
                            onClick={() => void handleHandback(session)}
                          >
                            Hand back
                          </Button>
                        )
                    }
                  ]}
                />
              </Card>
            )}
          </>
        )}
      </Space>
    </main>
  );
}
