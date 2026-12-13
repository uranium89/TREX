import { useCallback, useEffect, useRef, useState } from 'react';

import {
  Alert,
  Button,
  Card,
  Descriptions,
  Drawer,
  Input,
  Select,
  Space,
  Table,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { listToolExecutions } from '../../api/operations';
import type { ToolExecutionItem } from '../../api/types';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc, shortId } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

const ALL_VALUE = '__all__';
const STATUS_VALUES = ['Allowed', 'Denied', 'Failed', 'Info'];

export default function ToolExecutionPage() {
  const [runs, setRuns] = useState<ToolExecutionItem[]>([]);
  const [selected, setSelected] = useState<ToolExecutionItem | null>(null);
  const [toolFilter, setToolFilter] = useState('');
  const [statusFilter, setStatusFilter] = useState(ALL_VALUE);
  const [searchText, setSearchText] = useState('');
  const [appliedTool, setAppliedTool] = useState('');
  const [appliedSearch, setAppliedSearch] = useState('');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(25);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const filterTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listToolExecutions(
          {
            tool: appliedTool || undefined,
            status: statusFilter === ALL_VALUE ? undefined : statusFilter,
            q: appliedSearch || undefined,
            page,
            pageSize
          },
          signal
        );
        if (!signal?.aborted) {
          setRuns(result.items);
          setTotal(result.total);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Tool runs could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [appliedSearch, appliedTool, page, pageSize, statusFilter]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(
    () => () => {
      if (filterTimer.current !== null) {
        clearTimeout(filterTimer.current);
      }
    },
    []
  );

  function scheduleTextFilters(tool: string, search: string): void {
    if (filterTimer.current !== null) {
      clearTimeout(filterTimer.current);
    }

    filterTimer.current = setTimeout(() => {
      setAppliedTool(tool);
      setAppliedSearch(search);
      setPage(1);
    }, 250);
  }

  const columns: ColumnsType<ToolExecutionItem> = [
    {
      title: 'Time (UTC)',
      dataIndex: 'startedAtUtc',
      key: 'startedAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Engagement',
      key: 'engagement',
      render: (_value: unknown, run) =>
        run.engagementName.trim().length > 0
          ? run.engagementName
          : shortId(run.engagementId)
    },
    {
      title: 'Tool',
      dataIndex: 'toolName',
      key: 'toolName',
      render: (value: string) => <Tag>{value}</Tag>
    },
    { title: 'Target', dataIndex: 'target', key: 'target' },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Exit',
      dataIndex: 'exitCode',
      key: 'exitCode',
      render: (value: number | null) => value ?? '—'
    },
    {
      title: 'Duration',
      dataIndex: 'durationMs',
      key: 'durationMs',
      render: (value: number | null) => (value !== null ? `${value} ms` : '—')
    },
    {
      title: 'Open',
      key: 'open',
      render: (_value: unknown, run) => (
        <Button size="small" onClick={() => setSelected(run)}>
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
              Tool Execution
            </Title>
            <Paragraph type="secondary" style={{ marginBottom: 0 }}>
              Read-only telemetry over sandboxed tool runs. This view cannot
              execute commands.
            </Paragraph>
          </div>
          <Button onClick={() => void load()} disabled={loading}>
            Refresh
          </Button>
        </div>

        <Card title="Tool filters" aria-label="Tool filters">
          <Space wrap>
            <div>
              <label htmlFor="tool-name">Tool</label>
              <Input
                id="tool-name"
                placeholder="nmap"
                value={toolFilter}
                onChange={(event) => {
                  setToolFilter(event.target.value);
                  scheduleTextFilters(event.target.value, appliedSearch);
                }}
                style={{ width: 200, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="tool-status">Status</label>
              <Select
                id="tool-status"
                aria-label="Tool run status"
                value={statusFilter}
                onChange={(value) => {
                  setStatusFilter(value);
                  setPage(1);
                }}
                options={[
                  { value: ALL_VALUE, label: 'All' },
                  ...STATUS_VALUES.map((status) => ({
                    value: status,
                    label: status
                  }))
                ]}
                style={{ width: 160, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="tool-search">Search</label>
              <Input
                id="tool-search"
                value={searchText}
                onChange={(event) => {
                  setSearchText(event.target.value);
                  scheduleTextFilters(appliedTool, event.target.value);
                }}
                style={{ width: 220, display: 'block' }}
              />
            </div>
            <Text type="secondary">{total} runs</Text>
          </Space>
        </Card>

        {loading && runs.length === 0 ? (
          <PageSkeleton rows={6} label="Loading tool runs…" />
        ) : error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : runs.length === 0 ? (
          <Alert type="info" showIcon title="No tool runs match." />
        ) : (
          <Card>
            <Table<ToolExecutionItem>
              rowKey="id"
              aria-label="Tool runs"
              columns={columns}
              dataSource={runs}
              loading={loading}
              pagination={{
                current: page,
                pageSize,
                total,
                showSizeChanger: true,
                pageSizeOptions: [25, 50, 100],
                onChange: (nextPage, nextPageSize) => {
                  setPage(nextPage);
                  setPageSize(nextPageSize);
                }
              }}
            />
          </Card>
        )}
      </Space>

      <Drawer
        title={selected?.toolName ?? 'Tool run'}
        open={selected !== null}
        onClose={() => setSelected(null)}
        size={640}
        destroyOnHidden
      >
        {selected ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Descriptions column={1} size="small">
              <Descriptions.Item label="Status">
                <StatusBadge status={selected.status} />
              </Descriptions.Item>
              <Descriptions.Item label="Started">
                {formatUtc(selected.startedAtUtc)}
              </Descriptions.Item>
              <Descriptions.Item label="Target">
                {selected.target}
              </Descriptions.Item>
              <Descriptions.Item label="Exit code">
                {selected.exitCode ?? '—'}
              </Descriptions.Item>
              <Descriptions.Item label="Duration">
                {selected.durationMs !== null
                  ? `${selected.durationMs} ms`
                  : '—'}
              </Descriptions.Item>
            </Descriptions>
            <div>
              <Title level={5}>Redacted arguments</Title>
              <pre style={{ whiteSpace: 'pre-wrap', margin: 0 }}>
                {selected.redactedArgs}
              </pre>
            </div>
            <div>
              <Title level={5}>Redacted output excerpt</Title>
              <pre style={{ whiteSpace: 'pre-wrap', margin: 0 }}>
                {selected.redactedOutputExcerpt}
              </pre>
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
