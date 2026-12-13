import { useCallback, useEffect, useState } from 'react';

import { Alert, Button, Card, Select, Space, Tag, Typography } from 'antd';

import { getSessions } from '../../../api/governance';
import type { SessionStreamView } from '../../../api/types';
import PageSkeleton from '../../common/PageSkeleton';
import { formatUtc } from '../../../lib/format';

const { Text } = Typography;

const STREAMS = [
  { slug: 'main', label: 'Main Agent' },
  { slug: 'planner', label: 'Planner' },
  { slug: 'system', label: 'System events' },
  { slug: 'worker', label: 'Workers' }
] as const;

type StreamSlug = (typeof STREAMS)[number]['slug'];

const REFRESH_MS = 5000;

/**
 * Live session streams (main/planner/system/workers). Auto-refreshes every
 * 5 seconds while mounted; timers and in-flight requests are cancelled on
 * unmount. Event content is server-redacted and rendered as plain text.
 */
export default function SessionsPanel({
  engagementId
}: {
  engagementId: string;
}) {
  const [sessions, setSessions] = useState<SessionStreamView | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [stream, setStream] = useState<StreamSlug>('main');
  const [selectedWorker, setSelectedWorker] = useState('');

  const load = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const result = await getSessions(engagementId, signal);
        if (!signal?.aborted) {
          setSessions(result);
          setError(null);
          setSelectedWorker((current) =>
            current.length > 0
              ? current
              : (result.workers[0]?.workerId ?? '')
          );
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'Session streams could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [engagementId]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    const timer = setInterval(() => void load(), REFRESH_MS);
    return () => {
      controller.abort();
      clearInterval(timer);
    };
  }, [load]);

  if (loading && sessions === null) {
    return <PageSkeleton rows={4} label="Loading session streams…" />;
  }

  if (error !== null && sessions === null) {
    return <Alert type="error" showIcon role="alert" title={error} />;
  }

  if (sessions === null) {
    return <Text type="secondary">No session activity recorded yet.</Text>;
  }

  const effectiveWorker =
    selectedWorker.length > 0
      ? selectedWorker
      : (sessions.workers[0]?.workerId ?? '');

  const events =
    stream === 'planner'
      ? sessions.planner
      : stream === 'system'
        ? sessions.systemEvents
        : stream === 'worker'
          ? sessions.workerEvents.filter(
              (event) => event.workerId === effectiveWorker
            )
          : sessions.mainAgent;

  return (
    <Card
      title="Sessions"
      aria-label="Sessions"
      extra={
        <Space wrap role="group" aria-label="Session stream">
          {STREAMS.map((candidate) => (
            <Button
              key={candidate.slug}
              size="small"
              type={stream === candidate.slug ? 'primary' : 'default'}
              onClick={() => setStream(candidate.slug)}
            >
              {candidate.label}
            </Button>
          ))}
          <Button size="small" onClick={() => void load()} disabled={loading}>
            Refresh
          </Button>
        </Space>
      }
    >
      <Text type="secondary" style={{ display: 'block', marginBottom: 16 }}>
        Auto-refreshes every 5 seconds while this tab is open. Last update{' '}
        {formatUtc(sessions.generatedAtUtc)}.
      </Text>

      {error !== null ? (
        <Alert
          type="warning"
          showIcon
          role="alert"
          title={error}
          style={{ marginBottom: 16 }}
        />
      ) : null}

      {stream === 'worker' ? (
        <div style={{ marginBottom: 16 }}>
          <label htmlFor="worker-select">Worker</label>
          <Select
            id="worker-select"
            aria-label="Worker"
            value={effectiveWorker || undefined}
            placeholder="No workers"
            onChange={(value) => setSelectedWorker(value)}
            options={sessions.workers.map((worker) => ({
              value: worker.workerId,
              label: `${worker.workerId} (${worker.eventCount} events)`
            }))}
            style={{ width: 280, display: 'block' }}
          />
        </div>
      ) : null}

      {events.length === 0 ? (
        <Text type="secondary">No events in this stream yet.</Text>
      ) : (
        <ol style={{ listStyle: 'none', margin: 0, padding: 0 }}>
          {events.map((event) => (
            <li
              key={event.id}
              style={{
                display: 'flex',
                gap: 12,
                border: '1px solid',
                borderRadius: 6,
                padding: 12,
                marginBottom: 12
              }}
            >
              <Tag>{event.kind}</Tag>
              <div style={{ minWidth: 0, flex: 1 }}>
                <Text strong>{event.title}</Text>
                <div>{event.detail}</div>
                <Text type="secondary" style={{ fontSize: 12 }}>
                  {formatUtc(event.occurredAtUtc)} · {event.actor ?? 'system'}
                  {event.workerId ? ` · ${event.workerId}` : ''}
                </Text>
              </div>
            </li>
          ))}
        </ol>
      )}
    </Card>
  );
}
