import { useCallback, useEffect, useRef, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Col,
  Drawer,
  Input,
  Row,
  Space,
  Statistic,
  Table,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router-dom';

import { getLlmRecordingSummary, listLlmCalls } from '../../api/operations';
import type { LlmCallRecordItem, LlmRecordingSummary } from '../../api/types';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc, shortId } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

export default function LlmRecordingPage() {
  const [calls, setCalls] = useState<LlmCallRecordItem[]>([]);
  const [summary, setSummary] = useState<LlmRecordingSummary | null>(null);
  const [selected, setSelected] = useState<LlmCallRecordItem | null>(null);
  const [searchText, setSearchText] = useState('');
  const [appliedQuery, setAppliedQuery] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const searchTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const [loadedSummary, result] = await Promise.all([
          getLlmRecordingSummary(signal),
          listLlmCalls({ q: appliedQuery || undefined, page, pageSize }, signal)
        ]);
        if (!signal?.aborted) {
          setSummary(loadedSummary);
          setCalls(result.items);
          setTotal(result.total);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'LLM calls could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [appliedQuery, page, pageSize]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(
    () => () => {
      if (searchTimer.current !== null) {
        clearTimeout(searchTimer.current);
      }
    },
    []
  );

  function handleSearchChange(value: string): void {
    setSearchText(value);
    if (searchTimer.current !== null) {
      clearTimeout(searchTimer.current);
    }

    searchTimer.current = setTimeout(() => {
      setAppliedQuery(value);
      setPage(1);
    }, 250);
  }

  const columns: ColumnsType<LlmCallRecordItem> = [
    {
      title: 'Time (UTC)',
      dataIndex: 'createdAtUtc',
      key: 'createdAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Engagement',
      key: 'engagement',
      render: (_value: unknown, call) => (
        <Link to={`/engagements/${call.engagementId}?tab=sessions`}>
          {call.engagementName.trim().length > 0
            ? call.engagementName
            : shortId(call.engagementId)}
        </Link>
      )
    },
    { title: 'Worker', dataIndex: 'workerId', key: 'workerId' },
    {
      title: 'Outcome',
      dataIndex: 'outcome',
      key: 'outcome',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Provenance',
      dataIndex: 'provenance',
      key: 'provenance'
    },
    {
      title: 'Redacted excerpt',
      dataIndex: 'excerpt',
      key: 'excerpt',
      render: (value: string, call) => (
        <span>
          {value}{' '}
          {call.truncated ? <StatusBadge status="warning" label="truncated" /> : null}
        </span>
      )
    },
    {
      title: 'Open',
      key: 'open',
      render: (_value: unknown, call) => (
        <Button size="small" onClick={() => setSelected(call)}>
          View
        </Button>
      )
    }
  ];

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
              LLM Recording
            </Title>
            <Paragraph type="secondary" style={{ marginBottom: 0 }}>
              Redacted model-call ledger. Prompts and responses are not retained raw
              here; token totals come from budget accounting.
            </Paragraph>
          </div>
          <Button onClick={() => void load()} disabled={loading}>
            Refresh
          </Button>
        </div>

        {summary ? (
          <Row gutter={[16, 16]}>
            <Col xs={24} sm={12} lg={6}>
              <Card>
                <Statistic title="Model calls" value={summary.modelCalls} />
              </Card>
            </Col>
            <Col xs={24} sm={12} lg={6}>
              <Card>
                <Statistic title="Failed calls" value={summary.failedCalls} />
              </Card>
            </Col>
            <Col xs={24} sm={12} lg={6}>
              <Card>
                <Statistic
                  title="Tokens consumed"
                  value={summary.totalTokens}
                  formatter={(value) => Number(value).toLocaleString('en-US')}
                />
              </Card>
            </Col>
            <Col xs={24} sm={12} lg={6}>
              <Card>
                <Statistic title="Active workers" value={summary.activeWorkers} />
              </Card>
            </Col>
          </Row>
        ) : null}

        <Card title="Recording filters" aria-label="Recording filters">
          <Space wrap>
            <div>
              <label htmlFor="llm-q">Search</label>
              <Input
                id="llm-q"
                placeholder="worker, provenance, excerpt"
                value={searchText}
                onChange={(event) => handleSearchChange(event.target.value)}
                style={{ width: 280, display: 'block' }}
              />
            </div>
            <Text type="secondary">{total} calls</Text>
            <Text type="secondary">
              Updated: {summary ? formatUtc(summary.generatedAtUtc) : '—'}
            </Text>
          </Space>
        </Card>

        {loading && calls.length === 0 ? (
          <PageSkeleton rows={6} label="Loading LLM calls…" />
        ) : error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : calls.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="No model calls recorded for this tenant."
          />
        ) : (
          <Card>
            <Table<LlmCallRecordItem>
              rowKey="id"
              aria-label="Model calls"
              columns={columns}
              dataSource={calls}
              loading={loading}
              pagination={{
                current: page,
                pageSize,
                total,
                showSizeChanger: true,
                pageSizeOptions: [20, 50, 100],
                onChange: (nextPage, nextPageSize) => {
                  setPage(nextPage);
                  setPageSize(nextPageSize);
                }
              }}
            />
          </Card>
        )}

        <Paragraph type="secondary">
          Cache-hit and provider-failover counters are not yet persisted per call;
          this ledger reports only what the redacted trace and budget stores can
          prove.
        </Paragraph>
      </Space>

      <Drawer
        title={selected ? `LLM call ${shortId(selected.id)}` : 'LLM call'}
        open={selected !== null}
        onClose={() => setSelected(null)}
        size={640}
        destroyOnHidden
      >
        {selected ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <CallDetails call={selected} />
            <div>
              <Title level={5}>Redacted excerpt</Title>
              <pre style={{ whiteSpace: 'pre-wrap', margin: 0 }}>
                {selected.excerpt}
              </pre>
              {selected.truncated ? (
                <StatusBadge status="warning" label="truncated" />
              ) : null}
            </div>
            <Button type="text" onClick={() => setSelected(null)}>
              Close
            </Button>
          </Space>
        ) : null}
      </Drawer>
    </main>
  );
}

function CallDetails({ call }: { call: LlmCallRecordItem }) {
  return (
    <Space orientation="vertical" size="small" style={{ width: '100%' }}>
      <Text>
        <Text strong>Outcome:</Text> <StatusBadge status={call.outcome} />
      </Text>
      <Text>
        <Text strong>Worker:</Text> {call.workerId}
      </Text>
      <Text>
        <Text strong>Provenance:</Text> {call.provenance}
      </Text>
      <Text>
        <Text strong>Engagement:</Text> {call.engagementName || shortId(call.engagementId)}
      </Text>
      <Text>
        <Text strong>Time (UTC):</Text> {formatUtc(call.createdAtUtc)}
      </Text>
    </Space>
  );
}
