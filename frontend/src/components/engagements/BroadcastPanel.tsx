import { useCallback, useEffect, useState } from 'react';

import { Alert, Button, Card, Space, Tag, Typography } from 'antd';

import { getBroadcast } from '../../api/governance';
import type { BroadcastItem } from '../../api/types';
import PageSkeleton from '../common/PageSkeleton';
import { formatUtc } from '../../lib/format';

const { Text } = Typography;

const FILTERS = ['All', 'Planner', 'Worker', 'Governance', 'Guardrail'] as const;
type BroadcastFilter = (typeof FILTERS)[number];

function matchesFilter(item: BroadcastItem, filter: BroadcastFilter): boolean {
  switch (filter) {
    case 'Planner':
      return item.kind === 'intent';
    case 'Worker':
      return item.kind === 'trace';
    case 'Governance':
      return item.kind === 'audit';
    case 'Guardrail': {
      if (item.kind !== 'audit') {
        return false;
      }

      const title = item.title.toLowerCase();
      return (
        title.includes('stop') ||
        title.includes('deny') ||
        title.includes('block') ||
        title.includes('approval')
      );
    }
    default:
      return true;
  }
}

/** Engagement activity broadcast with client-side kind filters and cursor paging. */
export default function BroadcastPanel({ engagementId }: { engagementId: string }) {
  const [items, setItems] = useState<BroadcastItem[]>([]);
  const [cursor, setCursor] = useState<string | null>(null);
  const [filter, setFilter] = useState<BroadcastFilter>('All');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const page = await getBroadcast(engagementId, undefined, 100, signal);
        if (!signal?.aborted) {
          setItems(page.items);
          setCursor(page.nextCursor);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Activity could not be loaded.'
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
    return () => controller.abort();
  }, [load]);

  async function loadOlder(): Promise<void> {
    if (cursor === null) {
      return;
    }

    setLoading(true);
    setError(null);
    try {
      const page = await getBroadcast(engagementId, cursor);
      setItems((current) => [...current, ...page.items]);
      setCursor(page.nextCursor);
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'Older activity could not be loaded.'
      );
    } finally {
      setLoading(false);
    }
  }

  const filtered = items.filter((item) => matchesFilter(item, filter));

  return (
    <Card
      title="Broadcast"
      aria-label="Broadcast"
      extra={
        <Space wrap role="group" aria-label="Activity filters">
          {FILTERS.map((value) => (
            <Button
              key={value}
              size="small"
              type={filter === value ? 'primary' : 'default'}
              onClick={() => setFilter(value)}
            >
              {value}
            </Button>
          ))}
          <Button size="small" onClick={() => void load()} disabled={loading}>
            Refresh
          </Button>
        </Space>
      }
    >
      {loading && items.length === 0 ? (
        <PageSkeleton rows={4} label="Loading activity…" />
      ) : error !== null ? (
        <Alert type="error" showIcon role="alert" title={error} />
      ) : filtered.length === 0 ? (
        <Text type="secondary">No activity yet.</Text>
      ) : (
        <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
          <ol style={{ listStyle: 'none', margin: 0, padding: 0 }}>
            {filtered.map((item) => (
              <li
                key={item.id}
                style={{
                  display: 'flex',
                  gap: 12,
                  border: '1px solid',
                  borderRadius: 6,
                  padding: 12,
                  marginBottom: 12
                }}
              >
                <Tag>{item.kind}</Tag>
                <div style={{ minWidth: 0, flex: 1 }}>
                  <Text strong>{item.title}</Text>
                  <div>{item.detail}</div>
                  <Text type="secondary" style={{ fontSize: 12 }}>
                    {formatUtc(item.occurredAtUtc)} · {item.actor ?? 'system'}
                  </Text>
                </div>
              </li>
            ))}
          </ol>
          {cursor !== null ? (
            <Button onClick={() => void loadOlder()} disabled={loading}>
              Load older
            </Button>
          ) : null}
        </Space>
      )}
    </Card>
  );
}
