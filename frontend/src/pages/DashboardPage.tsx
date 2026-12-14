import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Col,
  Input,
  Row,
  Space,
  Statistic,
  Table,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link, useNavigate } from 'react-router-dom';

import {
  clearGlobalStop,
  getDashboard,
  stopGlobal,
  transitionEngagement
} from '../api/governance';
import type { DashboardSummary } from '../api/types';
import ConfirmActionModal from '../components/common/ConfirmActionModal';
import PageSkeleton from '../components/common/PageSkeleton';
import StatusBadge from '../components/common/StatusBadge';
import QuickUrlScanModal from '../components/engagements/QuickUrlScanModal';
import { formatUtc, shortId } from '../lib/format';

const { Title } = Typography;

interface PendingTransition {
  id: string;
  name: string;
  action: 'pause' | 'resume';
}

interface SeverityRow {
  severity: string;
  count: number;
}

export default function DashboardPage() {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [summary, setSummary] = useState<DashboardSummary | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [globalStopReason, setGlobalStopReason] = useState('');
  const [pendingTransition, setPendingTransition] =
    useState<PendingTransition | null>(null);
  const [confirmStop, setConfirmStop] = useState(false);
  const [confirmClearStop, setConfirmClearStop] = useState(false);
  const [quickScanOpen, setQuickScanOpen] = useState(false);

  const load = useCallback(async (signal?: AbortSignal) => {
    setLoading(true);
    setLoadError(null);
    try {
      const result = await getDashboard(signal);
      if (!signal?.aborted) {
        setSummary(result);
      }
    } catch (caught) {
      if (!signal?.aborted) {
        setLoadError(
          caught instanceof Error ? caught.message : 'The dashboard could not be loaded.'
        );
      }
    } finally {
      if (!signal?.aborted) {
        setLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function runAction(action: () => Promise<void>): Promise<void> {
    setBusy(true);
    setActionError(null);
    try {
      await action();
      await load();
    } catch (caught) {
      // Reconcile with authoritative server state (e.g. after a 409 Conflict).
      setActionError(
        caught instanceof Error ? caught.message : 'The action failed. Please retry.'
      );
      await load();
    } finally {
      setBusy(false);
    }
  }

  async function confirmTransition(): Promise<void> {
    if (pendingTransition === null) {
      return;
    }

    const { id, action } = pendingTransition;
    await runAction(async () => {
      await transitionEngagement(id, action);
      message.success(`Engagement ${action}d.`);
    });
  }

  async function confirmStopGlobal(): Promise<void> {
    const reason = globalStopReason.trim();
    await runAction(async () => {
      await stopGlobal(reason);
      setGlobalStopReason('');
      message.success('Global stop is now active.');
    });
  }

  async function confirmClearGlobalStop(): Promise<void> {
    await runAction(async () => {
      await clearGlobalStop();
      message.success('Global stop cleared.');
    });
  }

  if (loading && summary === null) {
    return (
      <main>
        <Title level={2}>Dashboard</Title>
        <PageSkeleton cards={5} rows={4} label="Loading dashboard…" />
      </main>
    );
  }

  if (summary === null) {
    return (
      <main>
        <Title level={2}>Dashboard</Title>
        <Alert
          type="error"
          showIcon
          role="alert"
          title="Could not load the dashboard"
          description={loadError ?? 'Unknown error.'}
          action={
            <Button size="small" onClick={() => void load()}>
              Retry
            </Button>
          }
        />
      </main>
    );
  }

  const severityRows: SeverityRow[] = [
    { severity: 'Critical', count: summary.findingsBySeverity.critical },
    { severity: 'High', count: summary.findingsBySeverity.high },
    { severity: 'Medium', count: summary.findingsBySeverity.medium },
    { severity: 'Low', count: summary.findingsBySeverity.low },
    { severity: 'Info', count: summary.findingsBySeverity.info }
  ];

  const severityColumns: ColumnsType<SeverityRow> = [
    {
      title: 'Severity',
      dataIndex: 'severity',
      key: 'severity',
      render: (value: string) => <StatusBadge status={value} />
    },
    { title: 'Count', dataIndex: 'count', key: 'count' }
  ];

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div
          style={{
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            gap: 12
          }}
        >
          <Title level={2} style={{ margin: 0, flex: 1 }}>
            Dashboard
          </Title>
          <Button type="primary" onClick={() => setQuickScanOpen(true)}>
            Quick Website Assessment
          </Button>
        </div>

        {actionError !== null ? (
          <Alert type="error" showIcon role="alert" title={actionError} />
        ) : null}

        {summary.globalStopActive ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title="Global stop is active"
            description={summary.globalStopReason ?? 'All work is halted.'}
            action={
              <Button
                size="small"
                disabled={busy}
                onClick={() => setConfirmClearStop(true)}
              >
                Clear global stop
              </Button>
            }
          />
        ) : null}

        <Row gutter={[16, 16]}>
          <Col xs={24} sm={12} lg={Math.floor(24 / 5)}>
            <Card>
              <Statistic
                title="Active runs"
                value={
                  summary.engagementsByState.running +
                  summary.engagementsByState.paused
                }
              />
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {summary.engagementsByState.running} running ·{' '}
                {summary.engagementsByState.paused} paused
              </Typography.Text>
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={Math.floor(24 / 5)}>
            <Card>
              <Statistic title="Pending approvals" value={summary.pendingApprovalsCount} />
              <Link to="/system/approvals" style={{ fontSize: 12 }}>
                Review approvals
              </Link>
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={Math.floor(24 / 5)}>
            <Card>
              <Statistic
                title="Critical / High"
                value={
                  summary.findingsBySeverity.critical +
                  summary.findingsBySeverity.high
                }
              />
              <Link to="/findings" style={{ fontSize: 12 }}>
                Open findings
              </Link>
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={Math.floor(24 / 5)}>
            <Card>
              <Statistic
                title="Total findings"
                value={
                  summary.findingsBySeverity.critical +
                  summary.findingsBySeverity.high +
                  summary.findingsBySeverity.medium +
                  summary.findingsBySeverity.low +
                  summary.findingsBySeverity.info
                }
              />
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {summary.findingsBySeverity.verifiedCount} verified ·{' '}
                {summary.findingsBySeverity.pendingCount} proposed
              </Typography.Text>
            </Card>
          </Col>
          <Col xs={24} sm={12} lg={Math.floor(24 / 5)}>
            <Card>
              <Statistic
                title="Tokens consumed"
                value={summary.totalTokensUsed}
                formatter={(value) => Number(value).toLocaleString('en-US')}
              />
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {summary.totalActiveWorkers} active workers
              </Typography.Text>
            </Card>
          </Col>
        </Row>

        <Card title="Active engagements" aria-label="Active engagements">
          {summary.activeEngagements.length === 0 ? (
            <Typography.Text type="secondary">
              {summary.engagementsByState.total === 0 &&
              summary.engagementsByState.draft === 0 &&
              summary.engagementsByState.pendingApproval === 0 &&
              summary.engagementsByState.approved === 0 &&
              summary.engagementsByState.completed === 0 &&
              summary.engagementsByState.aborted === 0 ? (
                <>
                  No engagements yet.{' '}
                  <Link to="/engagements">Create the first task</Link>.
                </>
              ) : (
                <>
                  No engagements are currently running or awaiting approval.{' '}
                  <Link to="/engagements">Open tasks</Link>.
                </>
              )}
            </Typography.Text>
          ) : (
            <Row gutter={[16, 16]}>
              {summary.activeEngagements.map((engagement) => (
                <Col key={engagement.id} xs={24} md={12} lg={8}>
                  <Card
                    title={
                      <Link to={`/engagements/${engagement.id}`}>
                        {engagement.name}
                      </Link>
                    }
                    extra={<StatusBadge status={engagement.state} />}
                  >
                    <Typography.Paragraph type="secondary">
                      Updated {formatUtc(engagement.updatedAtUtc)}
                    </Typography.Paragraph>
                    <Space>
                      <Button
                        size="small"
                        onClick={() => navigate(`/engagements/${engagement.id}`)}
                      >
                        Open
                      </Button>
                      {engagement.state === 'Running' ? (
                        <Button
                          size="small"
                          disabled={busy}
                          onClick={() =>
                            setPendingTransition({
                              id: engagement.id,
                              name: engagement.name,
                              action: 'pause'
                            })
                          }
                        >
                          Pause
                        </Button>
                      ) : engagement.state === 'Paused' ? (
                        <Button
                          size="small"
                          disabled={busy}
                          onClick={() =>
                            setPendingTransition({
                              id: engagement.id,
                              name: engagement.name,
                              action: 'resume'
                            })
                          }
                        >
                          Resume
                        </Button>
                      ) : null}
                    </Space>
                  </Card>
                </Col>
              ))}
            </Row>
          )}
        </Card>

        <Row gutter={[24, 24]}>
          <Col xs={24} lg={12}>
            <Card
              title="Findings by severity"
              aria-label="Findings by severity"
            >
              <Typography.Paragraph type="secondary">
                CVSS-based severity buckets
              </Typography.Paragraph>
              {severityRows.reduce((sum, row) => sum + row.count, 0) === 0 ? (
                <Typography.Text type="secondary">
                  No findings recorded for this tenant.
                </Typography.Text>
              ) : (
                <Table<SeverityRow>
                  rowKey="severity"
                  columns={severityColumns}
                  dataSource={severityRows}
                  pagination={false}
                  size="small"
                />
              )}
            </Card>
          </Col>
          <Col xs={24} lg={12}>
            <Card title="Global stop" aria-label="Global stop">
              <Typography.Paragraph type="secondary">
                A global stop halts all tenants and engagements. It requires a reason
                and explicit confirmation, and is audited.
              </Typography.Paragraph>
              <Space orientation="vertical" style={{ width: '100%' }}>
                <label htmlFor="global-stop-reason">Reason</label>
                <Input
                  id="global-stop-reason"
                  value={globalStopReason}
                  onChange={(event) => setGlobalStopReason(event.target.value)}
                  maxLength={1000}
                  placeholder="Reason for stopping all work"
                />
                <Button
                  danger
                  type="primary"
                  disabled={busy || globalStopReason.trim().length === 0}
                  onClick={() => setConfirmStop(true)}
                >
                  Stop all work
                </Button>
              </Space>
            </Card>
          </Col>
        </Row>

        <Card title="Recent audit events" aria-label="Recent audit events">
          {summary.recentAudit.length === 0 ? (
            <Typography.Text type="secondary">No audit events yet.</Typography.Text>
          ) : (
            <Table
              rowKey={(record, index) =>
                `${record.occurredAtUtc}-${record.actorId}-${String(index ?? 0)}`
              }
              size="small"
              pagination={false}
              dataSource={summary.recentAudit}
              columns={[
                {
                  title: 'Time (UTC)',
                  dataIndex: 'occurredAtUtc',
                  key: 'occurredAtUtc',
                  render: (value: string) => formatUtc(value)
                },
                { title: 'Actor', dataIndex: 'actorId', key: 'actorId' },
                { title: 'Action', dataIndex: 'action', key: 'action' },
                {
                  title: 'Engagement',
                  dataIndex: 'engagementId',
                  key: 'engagementId',
                  render: (value: string | null) =>
                    value ? (
                      <Typography.Text code style={{ fontSize: 12 }}>
                        {shortId(value)}
                      </Typography.Text>
                    ) : (
                      '—'
                    )
                },
                {
                  title: 'Outcome',
                  dataIndex: 'outcome',
                  key: 'outcome',
                  render: (value: string) => <StatusBadge status={value} />
                }
              ]}
            />
          )}
        </Card>
      </Space>

      <ConfirmActionModal
        open={pendingTransition !== null}
        title={
          pendingTransition?.action === 'pause'
            ? `Pause '${pendingTransition.name}'?`
            : `Resume '${pendingTransition?.name ?? ''}'?`
        }
        description="This submits an audited lifecycle transition."
        confirmLabel={
          pendingTransition?.action === 'pause' ? 'Confirm pause' : 'Confirm resume'
        }
        busy={busy}
        onConfirm={() => confirmTransition()}
        onCancel={() => setPendingTransition(null)}
      />
      <ConfirmActionModal
        open={confirmStop}
        title="Stop all work?"
        description={`A global stop halts all tenants and engagements. Reason: ${globalStopReason.trim()}`}
        confirmLabel="Stop all work"
        destructive
        busy={busy}
        onConfirm={() => confirmStopGlobal()}
        onCancel={() => setConfirmStop(false)}
      />
      <ConfirmActionModal
        open={confirmClearStop}
        title="Clear the global stop?"
        description="Work will be allowed to resume across all tenants and engagements."
        confirmLabel="Clear global stop"
        busy={busy}
        onConfirm={() => confirmClearGlobalStop()}
        onCancel={() => setConfirmClearStop(false)}
      />
      <QuickUrlScanModal
        open={quickScanOpen}
        onClose={() => setQuickScanOpen(false)}
        onCreated={(engagementId) => navigate(`/engagements/${engagementId}`)}
      />
    </main>
  );
}
