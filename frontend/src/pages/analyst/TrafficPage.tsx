import { useCallback, useEffect, useRef, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Descriptions,
  Drawer,
  Form,
  Input,
  InputNumber,
  Modal,
  Select,
  Space,
  Table,
  Tabs,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { listFindings } from '../../api/findings';
import { listEngagementWorkspace } from '../../api/governance';
import {
  deleteTrafficHost,
  getTrafficDetail,
  getTrafficStatus,
  ingestTraffic,
  linkTrafficToFinding,
  listTraffic,
  purgeTraffic
} from '../../api/traffic';
import type {
  FindingListItem,
  RecordedHttpFlow,
  TrafficDetailView,
  TrafficStatusView
} from '../../api/types';
import ConfirmActionModal from '../../components/common/ConfirmActionModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc, shortId } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

const ALL_VALUE = '__all__';
const METHODS = ['GET', 'POST', 'PUT', 'DELETE', 'PATCH'];
const STATUS_CLASSES = ['2xx', '3xx', '4xx', '5xx'];
const PAGE_SIZE_OPTIONS = [50, 100];

interface IngestFormValues {
  engagementId: string;
  method: string;
  url: string;
  host: string;
  port: number;
  statusCode: number;
  contentType: string;
  responseSizeBytes: number;
  requestHeaders: string;
  requestBody?: string;
  responseHeaders: string;
  responseBody?: string;
}

function statusColor(statusCode: number): string {
  if (statusCode >= 200 && statusCode < 300) {
    return 'success';
  }

  if (statusCode >= 300 && statusCode < 400) {
    return 'default';
  }

  if (statusCode >= 400 && statusCode < 500) {
    return 'warning';
  }

  return 'error';
}

function parseHeadersJson(text: string): Record<string, string> {
  const trimmed = text.trim();
  if (trimmed.length === 0) {
    return {};
  }

  const parsed = JSON.parse(trimmed) as unknown;
  if (
    typeof parsed !== 'object' ||
    parsed === null ||
    Array.isArray(parsed)
  ) {
    throw new Error('Headers must be a JSON object of string values.');
  }

  const result: Record<string, string> = {};
  for (const [key, value] of Object.entries(parsed)) {
    result[key] = String(value);
  }

  return result;
}

export default function TrafficPage() {
  const { message } = App.useApp();
  const [ingestForm] = Form.useForm<IngestFormValues>();
  const [flows, setFlows] = useState<RecordedHttpFlow[]>([]);
  const [status, setStatus] = useState<TrafficStatusView | null>(null);
  const [engagements, setEngagements] = useState<{ id: string; name: string }[]>([]);
  const [linkFindings, setLinkFindings] = useState<FindingListItem[]>([]);

  const [hostFilter, setHostFilter] = useState('');
  const [methodFilter, setMethodFilter] = useState(ALL_VALUE);
  const [pathFilter, setPathFilter] = useState('');
  const [statusClassFilter, setStatusClassFilter] = useState(ALL_VALUE);
  const [bodyKeyword, setBodyKeyword] = useState('');
  const [minBytes, setMinBytes] = useState<number | undefined>(undefined);
  const [maxBytes, setMaxBytes] = useState<number | undefined>(undefined);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(50);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [expanded, setExpanded] = useState<TrafficDetailView | null>(null);
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [detailLoading, setDetailLoading] = useState(false);
  const [rawLoading, setRawLoading] = useState(false);
  const [rawError, setRawError] = useState<string | null>(null);

  const [confirmDelete, setConfirmDelete] = useState(false);
  const [confirmPurge, setConfirmPurge] = useState(false);
  const [linkOpen, setLinkOpen] = useState(false);
  const [linkFindingId, setLinkFindingId] = useState(ALL_VALUE);
  const [linkQuote, setLinkQuote] = useState('');
  const [linkError, setLinkError] = useState<string | null>(null);
  const [ingestOpen, setIngestOpen] = useState(false);
  const [ingestError, setIngestError] = useState<string | null>(null);
  const filterTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const [loadedStatus, result] = await Promise.all([
          getTrafficStatus(signal).catch(() => null),
          listTraffic(
            {
              host: hostFilter || undefined,
              method: methodFilter === ALL_VALUE ? undefined : methodFilter,
              path: pathFilter || undefined,
              bodyKeyword: bodyKeyword || undefined,
              statusClass:
                statusClassFilter === ALL_VALUE ? undefined : statusClassFilter,
              minBytes,
              maxBytes,
              page,
              pageSize
            },
            signal
          )
        ]);
        if (!signal?.aborted) {
          setStatus(loadedStatus);
          setFlows(result.items);
          setTotal(result.total);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Traffic could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [
      bodyKeyword,
      hostFilter,
      maxBytes,
      methodFilter,
      minBytes,
      page,
      pageSize,
      pathFilter,
      statusClassFilter
    ]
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

  /** Text filters apply on a short debounce, like the Blazor ValueChanged handlers. */
  function scheduleFilterApply(apply: () => void): void {
    if (filterTimer.current !== null) {
      clearTimeout(filterTimer.current);
    }

    filterTimer.current = setTimeout(() => {
      apply();
      setPage(1);
    }, 250);
  }

  async function openDetail(flow: RecordedHttpFlow): Promise<void> {
    if (expanded?.flow.id === flow.id && drawerOpen) {
      setDrawerOpen(false);
      setExpanded(null);
      return;
    }

    setRawError(null);
    setDetailLoading(true);
    setDrawerOpen(true);
    try {
      // Redacted by default; raw payloads require the explicit audited reveal.
      setExpanded(await getTrafficDetail(flow.id, false));
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'The flow could not be loaded.'
      );
      setDrawerOpen(false);
    } finally {
      setDetailLoading(false);
    }
  }

  async function revealRaw(): Promise<void> {
    if (expanded === null) {
      return;
    }

    setRawLoading(true);
    setRawError(null);
    try {
      setExpanded(await getTrafficDetail(expanded.flow.id, true));
      setStatusMessage('Raw reveal requested; access is audited.');
    } catch (caught) {
      setRawError(
        caught instanceof Error ? caught.message : 'The raw flow could not be revealed.'
      );
    } finally {
      setRawLoading(false);
    }
  }

  async function openLinkModal(): Promise<void> {
    setLinkError(null);
    setLinkQuote('');
    setLinkFindingId(ALL_VALUE);
    setLinkOpen(true);
    const first = flows.find((flow) => selectedIds.includes(flow.id));
    if (first) {
      try {
        const result = await listFindings({
          engagementId: first.engagementId,
          page: 1,
          pageSize: 100
        });
        setLinkFindings(result.items);
      } catch (caught) {
        setLinkError(
          caught instanceof Error ? caught.message : 'Findings could not be loaded.'
        );
      }
    }
  }

  async function handleLink(): Promise<void> {
    if (linkFindingId === ALL_VALUE) {
      setLinkError('Select a finding.');
      return;
    }

    setBusy(true);
    setLinkError(null);
    try {
      await linkTrafficToFinding({
        flowIds: selectedIds,
        findingId: linkFindingId,
        quote: linkQuote.trim().length > 0 ? linkQuote.trim() : null
      });
      setStatusMessage('Traffic linked to the finding.');
      message.success('Traffic linked to the finding.');
      setLinkOpen(false);
      setSelectedIds([]);
      await load();
    } catch (caught) {
      setLinkError(
        caught instanceof Error ? caught.message : 'The flows could not be linked.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handleIngest(values: IngestFormValues): Promise<void> {
    setBusy(true);
    setIngestError(null);
    try {
      const requestHeaders = parseHeadersJson(values.requestHeaders);
      const responseHeaders = parseHeadersJson(values.responseHeaders);
      const accepted = await ingestTraffic({
        engagementId: values.engagementId,
        flows: [
          {
            method: values.method,
            url: values.url,
            host: values.host,
            port: values.port,
            statusCode: values.statusCode,
            contentType: values.contentType,
            responseSizeBytes: values.responseSizeBytes,
            requestHeaders,
            requestBody: values.requestBody?.trim() ? values.requestBody : null,
            responseHeaders,
            responseBody: values.responseBody?.trim() ? values.responseBody : null
          }
        ]
      });
      message.success(`${accepted} flow(s) ingested.`);
      setIngestOpen(false);
      ingestForm.resetFields();
      await load();
    } catch (caught) {
      setIngestError(
        caught instanceof Error ? caught.message : 'The flow could not be ingested.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function openIngest(): Promise<void> {
    setIngestError(null);
    setIngestOpen(true);
    try {
      const result = await listEngagementWorkspace({ page: 1, pageSize: 100 });
      setEngagements(
        result.items.map((item) => ({ id: item.id, name: item.name }))
      );
    } catch {
      // Engagement options degrade gracefully; submit surfaces API errors.
    }
  }

  async function handleDeleteHost(): Promise<void> {
    setBusy(true);
    setActionError(null);
    try {
      const deleted = await deleteTrafficHost(hostFilter);
      setStatusMessage(`${deleted} flows deleted.`);
      message.success(`${deleted} flows deleted.`);
      setSelectedIds([]);
      await load();
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'The flows could not be deleted.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function handlePurge(): Promise<void> {
    setBusy(true);
    setActionError(null);
    try {
      const deleted = await purgeTraffic();
      setStatusMessage(`${deleted} flows purged.`);
      message.success(`${deleted} flows purged.`);
      setSelectedIds([]);
      await load();
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'Traffic could not be purged.'
      );
    } finally {
      setBusy(false);
    }
  }

  const columns: ColumnsType<RecordedHttpFlow> = [
    {
      title: 'Time (UTC)',
      dataIndex: 'timestampUtc',
      key: 'timestampUtc',
      render: (value: string) => formatUtc(value)
    },
    { title: 'Host', dataIndex: 'host', key: 'host' },
    {
      title: 'Method',
      dataIndex: 'method',
      key: 'method',
      render: (value: string) => <StatusBadge status={value} label={value} />
    },
    {
      title: 'URL',
      dataIndex: 'path',
      key: 'path',
      render: (value: string, flow) => (
        <Button type="link" size="small" onClick={() => void openDetail(flow)}>
          {value}
        </Button>
      )
    },
    {
      title: 'Status',
      dataIndex: 'statusCode',
      key: 'statusCode',
      render: (value: number) => (
        <span
          style={{
            color:
              statusColor(value) === 'error'
                ? '#dc2626'
                : statusColor(value) === 'warning'
                  ? '#d97706'
                  : statusColor(value) === 'success'
                    ? '#16a34a'
                    : undefined
          }}
        >
          {value}
        </span>
      )
    },
    {
      title: 'Content-Type',
      dataIndex: 'contentType',
      key: 'contentType',
      render: (value: string) => (value.trim().length > 0 ? value : '—')
    },
    {
      title: 'Size (B)',
      dataIndex: 'responseSizeBytes',
      key: 'responseSizeBytes'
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
              Traffic
            </Title>
            <Paragraph type="secondary" style={{ marginBottom: 0 }}>
              Recorded HTTP flows. Headers and bodies are redacted by default;
              secrets and cookies never appear in list responses.
            </Paragraph>
          </div>
          <Space wrap>
            {status ? (
              <>
                <StatusBadge
                  status={status.recording ? 'Active' : 'Disabled'}
                  label={status.recording ? 'Recording' : 'Not recording'}
                />
                <Text type="secondary">
                  {status.totalRecords} records · port {status.port}
                </Text>
              </>
            ) : null}
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
            <Button onClick={() => void openIngest()}>Ingest flow</Button>
          </Space>
        </div>

        {statusMessage !== null ? (
          <p role="status" aria-live="polite" className="sr-only">
            {statusMessage}
          </p>
        ) : null}
        {actionError !== null ? (
          <Alert type="error" showIcon role="alert" title={actionError} />
        ) : null}

        <Card title="Filters" aria-label="Filters">
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Space wrap>
              <div>
                <label htmlFor="traffic-host">Host</label>
                <Input
                  id="traffic-host"
                  placeholder="app.lab.example"
                  value={hostFilter}
                  onChange={(event) => {
                    const value = event.target.value;
                    setHostFilter(value);
                    scheduleFilterApply(() => setHostFilter(value));
                  }}
                  style={{ width: 200, display: 'block' }}
                />
              </div>
              <div>
                <label htmlFor="traffic-method">Method</label>
                <Select
                  id="traffic-method"
                  aria-label="HTTP method"
                  value={methodFilter}
                  onChange={(value) => {
                    setMethodFilter(value);
                    setPage(1);
                  }}
                  options={[
                    { value: ALL_VALUE, label: 'All' },
                    ...METHODS.map((method) => ({ value: method, label: method }))
                  ]}
                  style={{ width: 140, display: 'block' }}
                />
              </div>
              <div>
                <label htmlFor="traffic-path">Path</label>
                <Input
                  id="traffic-path"
                  placeholder="/api/"
                  value={pathFilter}
                  onChange={(event) => {
                    const value = event.target.value;
                    setPathFilter(value);
                    scheduleFilterApply(() => setPathFilter(value));
                  }}
                  style={{ width: 200, display: 'block' }}
                />
              </div>
              <div>
                <label htmlFor="traffic-status">Status</label>
                <Select
                  id="traffic-status"
                  aria-label="Status class"
                  value={statusClassFilter}
                  onChange={(value) => {
                    setStatusClassFilter(value);
                    setPage(1);
                  }}
                  options={[
                    { value: ALL_VALUE, label: 'All' },
                    ...STATUS_CLASSES.map((statusClass) => ({
                      value: statusClass,
                      label: statusClass
                    }))
                  ]}
                  style={{ width: 120, display: 'block' }}
                />
              </div>
              <div>
                <label htmlFor="traffic-body">Response content</label>
                <Input
                  id="traffic-body"
                  placeholder="keyword"
                  value={bodyKeyword}
                  onChange={(event) => {
                    const value = event.target.value;
                    setBodyKeyword(value);
                    scheduleFilterApply(() => setBodyKeyword(value));
                  }}
                  style={{ width: 180, display: 'block' }}
                />
              </div>
              <div>
                <label htmlFor="traffic-min">Size min (B)</label>
                <InputNumber
                  id="traffic-min"
                  min={0}
                  value={minBytes}
                  onChange={(value) => {
                    setMinBytes(value ?? undefined);
                    setPage(1);
                  }}
                  style={{ display: 'block' }}
                />
              </div>
              <div>
                <label htmlFor="traffic-max">Size max (B)</label>
                <InputNumber
                  id="traffic-max"
                  min={0}
                  value={maxBytes}
                  onChange={(value) => {
                    setMaxBytes(value ?? undefined);
                    setPage(1);
                  }}
                  style={{ display: 'block' }}
                />
              </div>
            </Space>
            <Space wrap>
              <Button danger type="primary" onClick={() => setConfirmDelete(true)}>
                Delete this target
              </Button>
              <Button danger onClick={() => setConfirmPurge(true)}>
                Purge all
              </Button>
              <Text type="secondary">
                Purge and delete fail when an active legal hold covers a flow.
              </Text>
            </Space>
          </Space>
        </Card>

        {selectedIds.length > 0 ? (
          <Card role="status">
            <Space wrap>
              <Text strong>{selectedIds.length} flows selected</Text>
              <Button size="small" onClick={() => void openLinkModal()}>
                Link to finding
              </Button>
              <Button size="small" type="text" onClick={() => setSelectedIds([])}>
                Clear
              </Button>
            </Space>
          </Card>
        ) : null}

        {loading && flows.length === 0 ? (
          <PageSkeleton rows={6} label="Loading traffic…" />
        ) : error !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={error}
            action={
              <Button size="small" onClick={() => void load()}>
                Retry
              </Button>
            }
          />
        ) : flows.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="No traffic flows match these filters."
          />
        ) : (
          <Card>
            <Table<RecordedHttpFlow>
              rowKey="id"
              aria-label="HTTP flows"
              columns={columns}
              dataSource={flows}
              loading={loading}
              rowSelection={{
                selectedRowKeys: selectedIds,
                onChange: (keys) => setSelectedIds(keys.map(String))
              }}
              pagination={{
                current: page,
                pageSize,
                total,
                showSizeChanger: true,
                pageSizeOptions: PAGE_SIZE_OPTIONS,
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
        title={
          expanded
            ? `${expanded.flow.method} ${expanded.flow.url}`
            : 'Flow detail'
        }
        open={drawerOpen}
        onClose={() => {
          setDrawerOpen(false);
          setExpanded(null);
        }}
        size={720}
        destroyOnHidden
      >
        {detailLoading ? (
          <PageSkeleton rows={4} label="Loading flow…" />
        ) : expanded !== null ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Descriptions column={1} size="small">
              <Descriptions.Item label="Source">
                {expanded.flow.source} · SHA-256{' '}
                {expanded.flow.sha256Hash.slice(0, 12)}…
                {expanded.flow.evidenceId
                  ? ` · evidence ${shortId(expanded.flow.evidenceId)}`
                  : ''}
              </Descriptions.Item>
            </Descriptions>
            {expanded.raw ? (
              <Alert
                type="warning"
                showIcon
                title="Showing raw unredacted payloads (audited access)."
              />
            ) : null}
            {rawError !== null ? (
              <Alert type="error" showIcon role="alert" title={rawError} />
            ) : null}
            <Space wrap>
              <Button
                loading={rawLoading}
                disabled={expanded.raw}
                onClick={() => void revealRaw()}
              >
                {rawLoading ? 'Checking…' : 'Reveal raw (audited)'}
              </Button>
              <Button
                type="text"
                onClick={() => {
                  setDrawerOpen(false);
                  setExpanded(null);
                }}
              >
                Close
              </Button>
              <Text type="secondary" style={{ fontSize: 12 }}>
                Requires ReadRawEvidence; raw payloads are not retained.
              </Text>
            </Space>
            <Tabs
              items={[
                {
                  key: 'request',
                  label: 'Request',
                  children: (
                    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                      <div>
                        <Title level={5}>Request headers</Title>
                        <pre style={{ whiteSpace: 'pre-wrap', margin: 0 }}>
                          {expanded.requestHeaders}
                        </pre>
                      </div>
                      <div>
                        <Title level={5}>Request body preview</Title>
                        <pre style={{ whiteSpace: 'pre-wrap', margin: 0 }}>
                          {expanded.requestBody}
                        </pre>
                      </div>
                    </Space>
                  )
                },
                {
                  key: 'response',
                  label: 'Response',
                  children: (
                    <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                      <div>
                        <Title level={5}>Response headers</Title>
                        <pre style={{ whiteSpace: 'pre-wrap', margin: 0 }}>
                          {expanded.responseHeaders}
                        </pre>
                      </div>
                      <div>
                        <Title level={5}>Response body preview</Title>
                        <pre style={{ whiteSpace: 'pre-wrap', margin: 0 }}>
                          {expanded.responseBody}
                        </pre>
                      </div>
                    </Space>
                  )
                }
              ]}
            />
          </Space>
        ) : null}
      </Drawer>

      <Modal
        title={`Link ${selectedIds.length} flows to a finding`}
        open={linkOpen}
        onCancel={() => setLinkOpen(false)}
        footer={null}
        destroyOnHidden
      >
        <Paragraph type="secondary">
          The selected flow preview becomes verifiable evidence for the finding.
        </Paragraph>
        {linkError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={linkError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <div style={{ marginBottom: 16 }}>
          <label htmlFor="link-finding">Finding</label>
          <Select
            id="link-finding"
            aria-label="Finding"
            value={linkFindingId}
            onChange={setLinkFindingId}
            options={[
              { value: ALL_VALUE, label: 'Select a finding' },
              ...linkFindings.map((finding) => ({
                value: finding.id,
                label: `${finding.title} (${finding.severity})`
              }))
            ]}
            style={{ width: '100%' }}
          />
        </div>
        <div>
          <label htmlFor="link-quote">
            Quote (optional; defaults to the response preview)
          </label>
          <Input.TextArea
            id="link-quote"
            value={linkQuote}
            onChange={(event) => setLinkQuote(event.target.value)}
            maxLength={2000}
            rows={4}
          />
        </div>
        <Space style={{ marginTop: 16 }}>
          <Button onClick={() => setLinkOpen(false)}>Cancel</Button>
          <Button type="primary" loading={busy} onClick={() => void handleLink()}>
            Link
          </Button>
        </Space>
      </Modal>

      <Modal
        title="Ingest flow"
        open={ingestOpen}
        onCancel={() => setIngestOpen(false)}
        footer={null}
        destroyOnHidden
        width={680}
      >
        {ingestError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={ingestError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <Form<IngestFormValues>
          form={ingestForm}
          layout="vertical"
          onFinish={(values) => void handleIngest(values)}
          initialValues={{
            method: 'GET',
            port: 443,
            statusCode: 200,
            contentType: 'text/html',
            responseSizeBytes: 0,
            requestHeaders: '{}',
            responseHeaders: '{}'
          }}
        >
          <Form.Item
            label="Engagement"
            name="engagementId"
            rules={[{ required: true, message: 'Select an engagement.' }]}
          >
            <Select
              aria-label="Engagement"
              placeholder="Select an engagement"
              options={engagements.map((engagement) => ({
                value: engagement.id,
                label: engagement.name
              }))}
            />
          </Form.Item>
          <Form.Item label="Method" name="method">
            <Input />
          </Form.Item>
          <Form.Item
            label="URL"
            name="url"
            rules={[{ required: true, message: 'Enter the flow URL.' }]}
          >
            <Input placeholder="https://app.lab.example/login" />
          </Form.Item>
          <Form.Item label="Host" name="host">
            <Input />
          </Form.Item>
          <Form.Item label="Port" name="port">
            <InputNumber min={1} max={65535} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item label="Status code" name="statusCode">
            <InputNumber min={100} max={599} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item label="Content type" name="contentType">
            <Input />
          </Form.Item>
          <Form.Item label="Response size (bytes)" name="responseSizeBytes">
            <InputNumber min={0} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item
            label="Request headers (JSON object)"
            name="requestHeaders"
          >
            <Input.TextArea rows={2} />
          </Form.Item>
          <Form.Item label="Request body" name="requestBody">
            <Input.TextArea rows={3} />
          </Form.Item>
          <Form.Item
            label="Response headers (JSON object)"
            name="responseHeaders"
          >
            <Input.TextArea rows={2} />
          </Form.Item>
          <Form.Item label="Response body" name="responseBody">
            <Input.TextArea rows={3} />
          </Form.Item>
          <Space>
            <Button onClick={() => setIngestOpen(false)}>Cancel</Button>
            <Button type="primary" htmlType="submit" loading={busy}>
              Ingest flow
            </Button>
          </Space>
        </Form>
      </Modal>

      <ConfirmActionModal
        open={confirmDelete}
        title="Delete flows for host"
        description={`Remove all recorded flows for host '${hostFilter}'. This fails when an active legal hold covers a flow.`}
        confirmLabel="Delete flows"
        destructive
        busy={busy}
        onConfirm={() => handleDeleteHost()}
        onCancel={() => setConfirmDelete(false)}
      />
      <ConfirmActionModal
        open={confirmPurge}
        title="Purge all traffic"
        description="Delete every recorded traffic flow for this tenant. This fails when an active legal hold covers a flow."
        confirmLabel="Purge all"
        destructive
        busy={busy}
        onConfirm={() => handlePurge()}
        onCancel={() => setConfirmPurge(false)}
      />
    </main>
  );
}
