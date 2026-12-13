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
  Select,
  Space,
  Table,
  Tag,
  Timeline,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link } from 'react-router-dom';

import {
  getFinding,
  listFindings,
  reviewFindingSeverity,
  verifyFinding
} from '../../api/findings';
import { listEngagementWorkspace } from '../../api/governance';
import type {
  EvidenceDirection,
  FindingDetail,
  FindingListItem
} from '../../api/types';
import CreateFindingModal from '../../components/findings/CreateFindingModal';
import PageSkeleton from '../../components/common/PageSkeleton';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc, shortId } from '../../lib/format';

const { Title, Text, Paragraph } = Typography;

const ALL_VALUE = '__all__';
const STATUSES = ['Proposed', 'Verified', 'Rejected'];
const SEVERITIES = ['Critical', 'High', 'Medium', 'Low', 'Info'];
const PAGE_SIZE_OPTIONS = [10, 20, 50, 100];

interface ReviewValues {
  cvssV4Vector: string;
  cvssScore: number;
}

interface VerifyValues {
  evidenceId: string;
  direction: EvidenceDirection;
  quote: string;
}

export default function FindingsPage() {
  const { message } = App.useApp();
  const [reviewForm] = Form.useForm<ReviewValues>();
  const [verifyForm] = Form.useForm<VerifyValues>();
  const [findings, setFindings] = useState<FindingListItem[]>([]);
  const [engagements, setEngagements] = useState<{ id: string; name: string }[]>([]);
  const [searchText, setSearchText] = useState('');
  const [appliedQuery, setAppliedQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState(ALL_VALUE);
  const [severityFilter, setSeverityFilter] = useState(ALL_VALUE);
  const [engagementFilter, setEngagementFilter] = useState(ALL_VALUE);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [createOpen, setCreateOpen] = useState(false);

  const [detail, setDetail] = useState<FindingDetail | null>(null);
  const [detailOpen, setDetailOpen] = useState(false);
  const [detailLoading, setDetailLoading] = useState(false);
  const [detailError, setDetailError] = useState<string | null>(null);
  const [detailBusy, setDetailBusy] = useState(false);
  const searchTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await listFindings(
          {
            q: appliedQuery || undefined,
            status: statusFilter === ALL_VALUE ? undefined : statusFilter,
            severity:
              severityFilter === ALL_VALUE ? undefined : severityFilter,
            engagementId:
              engagementFilter === ALL_VALUE ? undefined : engagementFilter,
            page,
            pageSize
          },
          signal
        );
        if (!signal?.aborted) {
          setFindings(result.items);
          setTotal(result.total);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'Findings could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [appliedQuery, engagementFilter, page, pageSize, severityFilter, statusFilter]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const result = await listEngagementWorkspace({ page: 1, pageSize: 100 });
        if (!cancelled) {
          setEngagements(
            result.items.map((item) => ({ id: item.id, name: item.name }))
          );
        }
      } catch {
        // Engagement filter options degrade gracefully.
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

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

  async function openDetail(findingId: string): Promise<void> {
    setDetail(null);
    setDetailError(null);
    setActionError(null);
    setDetailLoading(true);
    setDetailOpen(true);
    try {
      const loaded = await getFinding(findingId);
      setDetail(loaded);
      reviewForm.setFieldsValue({
        cvssV4Vector: loaded.cvssV4Vector,
        cvssScore: loaded.finding.cvssScore
      });
    } catch (caught) {
      setDetailError(
        caught instanceof Error ? caught.message : 'The finding could not be loaded.'
      );
    } finally {
      setDetailLoading(false);
    }
  }

  async function reloadDetailAndList(): Promise<void> {
    if (detail !== null) {
      await openDetail(detail.finding.id);
    }

    await load();
  }

  async function handleReview(values: ReviewValues): Promise<void> {
    if (detail === null) {
      return;
    }

    setDetailBusy(true);
    setActionError(null);
    try {
      await reviewFindingSeverity(detail.finding.id, {
        cvssV4Vector: values.cvssV4Vector,
        cvssScore: values.cvssScore
      });
      message.success('Severity review recorded.');
      await reloadDetailAndList();
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'The review could not be recorded.'
      );
    } finally {
      setDetailBusy(false);
    }
  }

  async function handleVerify(values: VerifyValues): Promise<void> {
    if (detail === null) {
      return;
    }

    setDetailBusy(true);
    setActionError(null);
    try {
      await verifyFinding(detail.finding.id, {
        evidenceId: values.evidenceId.trim(),
        direction: values.direction,
        quote: values.quote
      });
      message.success('Finding verified against the quoted evidence.');
      verifyForm.resetFields();
      await reloadDetailAndList();
    } catch (caught) {
      setActionError(
        caught instanceof Error ? caught.message : 'Verification failed.'
      );
    } finally {
      setDetailBusy(false);
    }
  }

  const columns: ColumnsType<FindingListItem> = [
    {
      title: 'Severity',
      key: 'severity',
      render: (_value: unknown, finding) => (
        <Space size={4}>
          <StatusBadge status={finding.severity} />
          <Text>{finding.cvssScore.toFixed(1)}</Text>
        </Space>
      )
    },
    {
      title: 'Title',
      key: 'title',
      render: (_value: unknown, finding) => (
        <span>
          <Text strong>{finding.title}</Text>
          {finding.cweId ? (
            <Text type="secondary"> · {finding.cweId}</Text>
          ) : null}
        </span>
      )
    },
    {
      title: 'Engagement',
      key: 'engagement',
      render: (_value: unknown, finding) => (
        <Link to={`/engagements/${finding.engagementId}?tab=findings`}>
          {finding.engagementName.trim().length > 0
            ? finding.engagementName
            : shortId(finding.engagementId)}
        </Link>
      )
    },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Target',
      key: 'target',
      render: (_value: unknown, finding) =>
        `${finding.affectedHost}:${finding.affectedPort}`
    },
    {
      title: 'Evidence',
      dataIndex: 'evidenceCount',
      key: 'evidenceCount'
    },
    {
      title: 'Retests',
      key: 'retests',
      render: (_value: unknown, finding) =>
        `${finding.retestCount} (${finding.latestRetest ?? '—'})`
    },
    {
      title: 'Updated (UTC)',
      dataIndex: 'updatedAtUtc',
      key: 'updatedAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Action',
      key: 'actions',
      render: (_value: unknown, finding) => (
        <Button size="small" onClick={() => void openDetail(finding.id)}>
          Open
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
              Findings
            </Title>
            <Paragraph type="secondary" style={{ marginBottom: 0 }}>
              Cross-engagement findings workspace. Severity is shown from CVSS, and
              verification records remain bound to their original evidence.
            </Paragraph>
          </div>
          <Space wrap>
            <Button onClick={() => void load()} disabled={loading}>
              Refresh
            </Button>
            <Button type="primary" onClick={() => setCreateOpen(true)}>
              Create finding
            </Button>
          </Space>
        </div>

        {actionError !== null ? (
          <Alert type="error" showIcon role="alert" title={actionError} />
        ) : null}

        <Card title="Filters" aria-label="Filters">
          <Space wrap>
            <div>
              <label htmlFor="finding-search">Search</label>
              <Input
                id="finding-search"
                type="search"
                placeholder="Title, summary, host, CWE"
                value={searchText}
                onChange={(event) => handleSearchChange(event.target.value)}
                style={{ width: 260, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="finding-engagement">Engagement</label>
              <Select
                id="finding-engagement"
                aria-label="Engagement"
                value={engagementFilter}
                onChange={(value) => {
                  setEngagementFilter(value);
                  setPage(1);
                }}
                options={[
                  { value: ALL_VALUE, label: 'All engagements' },
                  ...engagements.map((engagement) => ({
                    value: engagement.id,
                    label: engagement.name
                  }))
                ]}
                style={{ width: 200, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="finding-status">Status</label>
              <Select
                id="finding-status"
                aria-label="Finding status"
                value={statusFilter}
                onChange={(value) => {
                  setStatusFilter(value);
                  setPage(1);
                }}
                options={[
                  { value: ALL_VALUE, label: 'All statuses' },
                  ...STATUSES.map((status) => ({ value: status, label: status }))
                ]}
                style={{ width: 180, display: 'block' }}
              />
            </div>
            <div>
              <label htmlFor="finding-severity">Severity</label>
              <Select
                id="finding-severity"
                aria-label="Finding severity"
                value={severityFilter}
                onChange={(value) => {
                  setSeverityFilter(value);
                  setPage(1);
                }}
                options={[
                  { value: ALL_VALUE, label: 'All severities' },
                  ...SEVERITIES.map((severity) => ({
                    value: severity,
                    label: severity
                  }))
                ]}
                style={{ width: 180, display: 'block' }}
              />
            </div>
            <div>
              <Text type="secondary">{total} findings</Text>
            </div>
          </Space>
        </Card>

        {loading && findings.length === 0 ? (
          <PageSkeleton rows={6} label="Loading findings…" />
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
        ) : findings.length === 0 ? (
          <Alert
            type="info"
            showIcon
            title="No findings match these filters."
          />
        ) : (
          <Card>
            <Table<FindingListItem>
              rowKey="id"
              aria-label="Findings"
              columns={columns}
              dataSource={findings}
              loading={loading}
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
        title={detail?.finding.title ?? 'Finding detail'}
        open={detailOpen}
        onClose={() => setDetailOpen(false)}
        size={640}
        destroyOnHidden
      >
        <Paragraph type="secondary">
          Finding detail, evidence, transitions, and retests.
        </Paragraph>
        {detailLoading ? (
          <PageSkeleton rows={4} label="Loading finding…" />
        ) : detailError !== null ? (
          <Alert type="error" showIcon role="alert" title={detailError} />
        ) : detail !== null ? (
          <Space orientation="vertical" size="large" style={{ width: '100%' }}>
            <div>
              <Space wrap>
                <StatusBadge status={detail.finding.severity} />
                <StatusBadge status={detail.finding.status} />
                <Text type="secondary">
                  CVSS {detail.finding.cvssScore.toFixed(1)} ·{' '}
                  {detail.finding.affectedHost}:{detail.finding.affectedPort}
                </Text>
              </Space>
              <Paragraph style={{ marginTop: 8 }}>{detail.summary}</Paragraph>
              <Paragraph type="secondary">
                Original claim: {detail.originalClaim}
              </Paragraph>
              <Paragraph type="secondary" style={{ fontSize: 12 }}>
                Vector {detail.cvssV4Vector} · source {detail.sourceKind} · created
                by {detail.createdBy} at {formatUtc(detail.createdAtUtc)}
              </Paragraph>
            </div>

            <div>
              <Title level={5}>Severity review</Title>
              <Form<ReviewValues>
                form={reviewForm}
                layout="vertical"
                onFinish={(values) => void handleReview(values)}
              >
                <Form.Item label="CVSS v4 vector" name="cvssV4Vector">
                  <Input id="review-vector" maxLength={200} />
                </Form.Item>
                <Form.Item label="CVSS score" name="cvssScore">
                  <Input id="review-score" type="number" min={0} max={10} step={0.1} />
                </Form.Item>
                <Button type="primary" htmlType="submit" loading={detailBusy}>
                  Record human review
                </Button>
              </Form>
            </div>

            <div>
              <Title level={5}>Verify against evidence</Title>
              <Form<VerifyValues>
                form={verifyForm}
                layout="vertical"
                onFinish={(values) => void handleVerify(values)}
              >
                <Form.Item
                  label="Evidence ID"
                  name="evidenceId"
                  rules={[{ required: true, message: 'Enter an evidence ID.' }]}
                >
                  <Input placeholder="Evidence ID from the list below" />
                </Form.Item>
                <Form.Item label="Direction" name="direction" initialValue="Response">
                  <Select
                    aria-label="Evidence direction"
                    options={[
                      { value: 'Request', label: 'Request' },
                      { value: 'Response', label: 'Response' },
                      { value: 'Artifact', label: 'Artifact' }
                    ]}
                  />
                </Form.Item>
                <Form.Item
                  label="Quote from evidence"
                  name="quote"
                  rules={[{ required: true, message: 'Quote the evidence text.' }]}
                >
                  <Input.TextArea rows={3} maxLength={2000} />
                </Form.Item>
                <Button type="primary" htmlType="submit" loading={detailBusy}>
                  Verify finding
                </Button>
              </Form>
            </div>

            <div>
              <Title level={5}>Evidence ({detail.evidence.length})</Title>
              {detail.evidence.length === 0 ? (
                <Text type="secondary">No evidence references yet.</Text>
              ) : (
                <ul style={{ margin: 0, paddingLeft: 18 }}>
                  {detail.evidence.map((evidence) => (
                    <li key={evidence.evidenceId}>
                      <Text code style={{ fontSize: 12 }}>
                        {shortId(evidence.evidenceId)}
                      </Text>{' '}
                      {evidence.direction} · SHA-256{' '}
                      {evidence.sha256.slice(0, 12)}…
                    </li>
                  ))}
                </ul>
              )}
            </div>

            <div>
              <Title level={5}>Transitions</Title>
              {detail.transitions.length === 0 ? (
                <Text type="secondary">No transitions recorded.</Text>
              ) : (
                <Timeline
                  items={detail.transitions.map((transition) => ({
                    key: transition.id,
                    children: (
                      <span>
                        <Text strong>
                          {transition.fromStatus} → {transition.toStatus}
                        </Text>{' '}
                        · {transition.actorId} ·{' '}
                        {formatUtc(transition.occurredAtUtc)}
                        {transition.detail ? (
                          <span style={{ display: 'block' }}>
                            <Text type="secondary">{transition.detail}</Text>
                          </span>
                        ) : null}
                      </span>
                    )
                  }))}
                />
              )}
            </div>

            <div>
              <Title level={5}>Retests ({detail.retests.length})</Title>
              {detail.retests.length === 0 ? (
                <Text type="secondary">No retests recorded.</Text>
              ) : (
                <ul style={{ margin: 0, paddingLeft: 18 }}>
                  {detail.retests.map((retest) => (
                    <li key={retest.id}>
                      <Text strong>{retest.result}</Text> · {retest.method} v
                      {retest.toolVersion} · {formatUtc(retest.retestedAtUtc)}{' '}
                      <Text type="secondary">· RoE {retest.roeReference}</Text>
                    </li>
                  ))}
                </ul>
              )}
              <Descriptions column={1} size="small" style={{ marginTop: 12 }}>
                <Descriptions.Item label="Finding ID">
                  <Tag>{shortId(detail.finding.id)}</Tag>
                </Descriptions.Item>
              </Descriptions>
            </div>
          </Space>
        ) : null}
      </Drawer>

      <CreateFindingModal
        open={createOpen}
        engagements={engagements}
        onClose={() => setCreateOpen(false)}
        onCreated={async () => {
          message.success('Finding created.');
          setPage(1);
          await load();
        }}
      />
    </main>
  );
}
