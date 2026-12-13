import { useCallback, useEffect, useMemo, useRef, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Select,
  Space,
  Tag,
  Typography
} from 'antd';

import { getSystemLogs } from '../../api/system';
import type { SystemLogEntry } from '../../api/types';

const { Title, Text } = Typography;

const ALL_VALUE = '__all__';
const LEVELS = ['Information', 'Warning', 'Error'];
const MAX_LINES = 1000;
const POLL_MS = 3000;

function levelColor(level: string): string {
  if (level === 'Warning') {
    return 'warning';
  }

  if (level === 'Error' || level === 'Critical') {
    return 'error';
  }

  return 'default';
}

function timeOfDay(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return iso;
  }

  const pad = (value: number, length = 2): string =>
    String(value).padStart(length, '0');
  return `${pad(date.getUTCHours())}:${pad(date.getUTCMinutes())}:${pad(date.getUTCSeconds())}.${pad(date.getUTCMilliseconds(), 3)}`;
}

/**
 * Bounded live log stream: polls incrementally by sequence every 3 seconds
 * while unpaused, caps the client buffer at 1000 lines, and cancels timers
 * and in-flight requests on unmount.
 */
export default function SystemLogsPage() {
  const [entries, setEntries] = useState<SystemLogEntry[]>([]);
  const lastSequenceRef = useRef(0);
  const [query, setQuery] = useState('');
  const [level, setLevel] = useState(ALL_VALUE);
  const [paused, setPaused] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const pausedRef = useRef(false);
  const filterRef = useRef({ level: ALL_VALUE, query: '' });

  const refresh = useCallback(async (signal?: AbortSignal) => {
    try {
      const { level: levelFilter, query: textFilter } = filterRef.current;
      const items = await getSystemLogs(
        {
          afterSeq: lastSequenceRef.current,
          level: levelFilter === ALL_VALUE ? undefined : levelFilter,
          q: textFilter || undefined,
          limit: 200
        },
        signal
      );
      if (signal?.aborted || items.length === 0) {
        return;
      }

      lastSequenceRef.current =
        items[items.length - 1]?.sequence ?? lastSequenceRef.current;
      setEntries((current) => {
        const next = [...current, ...items];
        return next.length > MAX_LINES ? next.slice(-MAX_LINES) : next;
      });
      setError(null);
    } catch (caught) {
      if (!signal?.aborted) {
        setError(
          caught instanceof Error ? caught.message : 'Logs could not be refreshed.'
        );
      }
    }
  }, []);

  // Initial load + filter reloads.
  useEffect(() => {
    filterRef.current = { level, query };
    setEntries([]);
    lastSequenceRef.current = 0;
  }, [level, query]);

  useEffect(() => {
    pausedRef.current = paused;
  }, [paused]);

  useEffect(() => {
    const controller = new AbortController();
    void refresh(controller.signal);
    const timer = setInterval(() => {
      if (!pausedRef.current) {
        void refresh();
      }
    }, POLL_MS);
    return () => {
      controller.abort();
      clearInterval(timer);
    };
  }, [refresh]);

  const warnings = useMemo(
    () => entries.filter((entry) => entry.level === 'Warning').length,
    [entries]
  );
  const errors = useMemo(
    () => entries.filter((entry) => entry.level === 'Error').length,
    [entries]
  );

  function clear(): void {
    setEntries([]);
    lastSequenceRef.current = 0;
  }

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div
          style={{
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 12
          }}
        >
          <div>
            <Title level={2} style={{ margin: 0 }}>
              System logs
            </Title>
            <Text type="secondary">
              Bounded, redacted backend log stream. Pause to inspect without losing
              the buffer.
            </Text>
          </div>
          <Space wrap>
            <Button
              type={paused ? 'primary' : 'default'}
              onClick={() => setPaused((current) => !current)}
            >
              {paused ? 'Resume' : 'Pause'}
            </Button>
            <Button onClick={clear}>Clear</Button>
          </Space>
        </div>

        <Card title="Log filters" aria-label="Log filters">
          <Space wrap>
            <div>
              <label htmlFor="log-filter">Filter (text / component)</label>
              <input
                id="log-filter"
                value={query}
                onChange={(event) => setQuery(event.target.value)}
                style={{ width: 280, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="log-level">Level</label>
              <Select
                id="log-level"
                aria-label="Log level"
                value={level}
                onChange={setLevel}
                options={[
                  { value: ALL_VALUE, label: 'All' },
                  ...LEVELS.map((value) => ({ value, label: value }))
                ]}
                style={{ width: 160, display: 'block' }}
              />
            </div>
            <Space wrap>
              <Tag>{entries.length} lines</Tag>
              <Tag color="warning">{warnings} warnings</Tag>
              <Tag color="error">{errors} errors</Tag>
            </Space>
          </Space>
        </Card>

        {error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : null}

        <Card>
          <div
            role="log"
            aria-live={paused ? 'off' : 'polite'}
            style={{
              fontFamily: 'ui-monospace, SFMono-Regular, Menlo, monospace',
              fontSize: 12,
              maxHeight: 520,
              overflowY: 'auto'
            }}
          >
            {entries.length === 0 ? (
              <Text type="secondary">No log lines yet.</Text>
            ) : (
              entries.map((entry) => (
                <div
                  key={entry.sequence}
                  style={{
                    display: 'flex',
                    gap: 12,
                    padding: '2px 0',
                    borderBottom: '1px solid rgb(0 0 0 / 4%)'
                  }}
                >
                  <Text type="secondary">{timeOfDay(entry.timestampUtc)}</Text>
                  <Tag color={levelColor(entry.level)}>{entry.level}</Tag>
                  <Text>{entry.category}</Text>
                  <span>{entry.message}</span>
                </div>
              ))
            )}
          </div>
        </Card>
      </Space>
    </main>
  );
}
